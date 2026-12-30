using System.Text.Json;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>
/// Generic master-table maintenance (Add / Edit / Active / Inactive) for the simple reference tables, driven by a fixed
/// whitelist of table definitions. Every identifier comes from <see cref="MasterTableDef"/> (never from the request), and
/// all values are passed as parameters, so no request text ever reaches the SQL text. 1 = Active, 2 = Inactive (departments: 0).
/// </summary>
public sealed class MasterTableService(IDbExecutor db, ILogger<MasterTableService> logger) : IMasterTableService
{
    private const int ActiveVal = 1, InactiveVal = 2;

    public IReadOnlyList<MasterTableMetaDto> Catalog() =>
        MasterTableDef.All.Values.Select(d => new MasterTableMetaDto(
            d.Key, d.Title, d.Pk, d.PkIdentity, d.ActiveCol is not null,
            d.ColumnsForForm().Select(c => new MasterColumnDto(c.Name, c.Label, c.Type, c.Required, c.MaxLen, c.Editable, c.InList)).ToList(),
            d.ActiveCol)).ToList();

    public MasterTableMetaDto Meta(string key)
    {
        var d = Def(key);
        return new MasterTableMetaDto(d.Key, d.Title, d.Pk, d.PkIdentity, d.ActiveCol is not null,
            d.ColumnsForForm().Select(c => new MasterColumnDto(c.Name, c.Label, c.Type, c.Required, c.MaxLen, c.Editable, c.InList)).ToList(),
            d.ActiveCol);
    }

    public async Task<IReadOnlyList<Dictionary<string, object?>>> ListAsync(string key, CancellationToken ct)
    {
        var d = Def(key);
        var cols = new List<string> { d.Pk };
        cols.AddRange(d.Columns.Where(c => c.InList).Select(c => c.Name));
        if (d.ActiveCol is not null) cols.Add(d.ActiveCol);
        var select = string.Join(", ", cols.Distinct().Select(Q));
        var sql = $"SELECT {select} FROM {Q(d.Table)} ORDER BY TRY_CONVERT(bigint, {Q(d.Pk)}), {Q(d.Pk)}";
        return await db.QueryAsync(sql, rd =>
        {
            var m = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < rd.FieldCount; i++) m[rd.GetName(i)] = rd.IsDBNull(i) ? null : rd.GetValue(i);
            return m;
        }, ct: ct);
    }

    public async Task<long> CreateAsync(CurrentUser by, string key, Dictionary<string, JsonElement> values, CancellationToken ct)
    {
        var d = Def(key);
        var p = new DbParams();
        var cols = new List<string>();        // column name
        var vals = new List<string>();        // value expression (parameter or SQL function)
        long pkOut = 0;

        await PrepareAsync(d, null, values, ct);
        var identity = d.PkIdentity || (d.PkGenerated && Convert.ToInt32(await db.ExecuteScalarAsync("SELECT ISNULL(COLUMNPROPERTY(OBJECT_ID(@T), @C, 'IsIdentity'), 0)", new { T = "dbo." + d.Table, C = d.Pk }, ct: ct) ?? 0) == 1);
        if (d.PkGenerated && !identity)
        {
            cols.Add(d.Pk); vals.Add($"(SELECT ISNULL(MAX(TRY_CONVERT(bigint, {Q(d.Pk)})), 0) + 1 FROM {Q(d.Table)} WITH (UPDLOCK, HOLDLOCK))");
        }
        else if (!identity)
        {
            var pk = Coerce(d, d.PkColumn, Get(values, d.Pk)) ?? throw new BadRequestException($"{d.PkLabel} is required.");
            var dup = Convert.ToInt32(await db.ExecuteScalarAsync($"SELECT COUNT(1) FROM {Q(d.Table)} WHERE {Q(d.Pk)} = @pk", new { pk }, ct: ct) ?? 0);
            if (dup > 0) throw new ConflictException($"{d.PkLabel} '{pk}' already exists.");
            cols.Add(d.Pk); vals.Add("@pk"); p.Add("pk", pk);
            pkOut = Convert.ToInt64(pk);
        }

        foreach (var c in d.Columns.Where(c => c.Editable))
        {
            var v = Coerce(d, c, Get(values, c.Name));
            if (c.Required && v is null) throw new BadRequestException($"{c.Label} is required.");
            if (v is null)
            {
                // Not supplied: numeric flag columns are usually NOT NULL, so default them to 0;
                // leave optional text columns out of the INSERT so they keep NULL / the DB default
                // (avoids "Cannot insert NULL" errors when a column is NOT NULL without a default).
                if (c.Type is "int" or "decimal") v = 0;
                else continue;
            }
            cols.Add(c.Name); vals.Add("@c_" + c.Name); p.Add("c_" + c.Name, v);
        }
        if (d.ActiveCol is not null && !cols.Contains(d.ActiveCol)) { cols.Add(d.ActiveCol); vals.Add("@c_active"); p.Add("c_active", ActiveVal); }

        var byNeeded = false;
        foreach (var a in d.Audit.Where(a => a.StartsWith("CR_")))
        {
            cols.Add(a); vals.Add(AuditValue(a));
            byNeeded |= a.EndsWith("USER") || a.EndsWith("LOGIN");
        }
        if (byNeeded) p.Add("by", by.UserName);

        var insert = $"INSERT INTO {Q(d.Table)} ({string.Join(", ", cols.Select(Q))}) ";
        if (identity || d.PkGenerated)
            pkOut = Convert.ToInt64(await db.ExecuteScalarAsync(insert + $"OUTPUT inserted.{Q(d.Pk)} VALUES ({string.Join(", ", vals)})", p, ct: ct) ?? 0L);
        else
            await db.ExecuteAsync(insert + $"VALUES ({string.Join(", ", vals)})", p, ct: ct);

        logger.LogInformation("Master {Table} row {Id} created by {By}", d.Table, pkOut, by.UserId);
        return pkOut;
    }

    public async Task UpdateAsync(CurrentUser by, string key, long id, Dictionary<string, JsonElement> values, CancellationToken ct)
    {
        var d = Def(key);
        await PrepareAsync(d, id, values, ct);
        var sets = new List<string>();
        var p = new DbParams().Add("id", id);
        foreach (var c in d.Columns.Where(c => c.Editable))
        {
            if (!values.ContainsKey(c.Name)) continue;
            var v = Coerce(d, c, Get(values, c.Name));
            if (c.Required && v is null) throw new BadRequestException($"{c.Label} is required.");
            sets.Add($"{Q(c.Name)} = @c_{c.Name}"); p.Add("c_" + c.Name, v);
        }
        if (sets.Count == 0) throw new BadRequestException("Nothing to update.");
        AppendChangeAudit(d, by, sets, p);
        var n = await db.ExecuteAsync($"UPDATE {Q(d.Table)} SET {string.Join(", ", sets)} WHERE {Q(d.Pk)} = @id", p, ct: ct);
        if (n == 0) throw new NotFoundException($"{d.Title} record not found.");
        // The departments show the description of their group.
        if (d.Key == "function-group") await db.ExecuteAsync("UPDATE F SET NF_DESC = G.CFG_DESC FROM NFA_FUNCTIONS F JOIN COMMON_FUNCTION_GROUP G ON G.CFG_CODE = F.NF_GROUP WHERE G.CFG_CODE = @id", new { id }, ct: ct);
        logger.LogInformation("Master {Table} row {Id} updated by {By}", d.Table, id, by.UserId);
    }

    public async Task SetActiveAsync(CurrentUser by, string key, long id, int active, CancellationToken ct)
    {
        var d = Def(key);
        if (d.ActiveCol is null) throw new BadRequestException($"{d.Title} does not support Active / Inactive.");
        if (active is not (ActiveVal or InactiveVal)) throw new BadRequestException("Active must be 1 (Active) or 2 (Inactive).");
        var sets = new List<string> { $"{Q(d.ActiveCol)} = @a" };
        var p = new DbParams().Add("a", active == ActiveVal ? ActiveVal : d.InactiveValue).Add("id", id);
        AppendChangeAudit(d, by, sets, p);
        var n = await db.ExecuteAsync($"UPDATE {Q(d.Table)} SET {string.Join(", ", sets)} WHERE {Q(d.Pk)} = @id", p, ct: ct);
        if (n == 0) throw new NotFoundException($"{d.Title} record not found.");
        logger.LogInformation("Master {Table} row {Id} set active={Active} by {By}", d.Table, id, active, by.UserId);
    }

    /// <summary>Append CH_DATE / CH_USER style change-audit assignments once, adding the @by parameter only if needed.</summary>
    private static void AppendChangeAudit(MasterTableDef d, CurrentUser by, List<string> sets, DbParams p)
    {
        var byNeeded = false;
        foreach (var a in d.Audit.Where(a => a.StartsWith("CH_")))
        {
            sets.Add($"{Q(a)} = {AuditValue(a)}");
            byNeeded |= a.EndsWith("USER") || a.EndsWith("LOGIN");
        }
        if (byNeeded) p.Add("by", by.UserName);
    }

    /// <summary>Checks and defaults of single tables.</summary>
    /// <param name="id">null = new row.</param>
    private async Task PrepareAsync(MasterTableDef d, long? id, Dictionary<string, JsonElement> values, CancellationToken ct)
    {
        if (d.Key == "functions")
        {
            values.Remove("NF_DESC");   // never taken from the request
            if (values.ContainsKey("NF_GROUP") && Coerce(d, d.Columns.First(c => c.Name == "NF_GROUP"), Get(values, "NF_GROUP")) is { } given)
            {
                var desc = await db.QueryFirstOrDefaultAsync("SELECT CFG_DESC FROM COMMON_FUNCTION_GROUP WHERE CFG_CODE = @G", r => r.Str("CFG_DESC"), new { G = Convert.ToInt64(given) }, ct: ct)
                    ?? throw new BadRequestException("Please select a function group from the list.");
                values["NF_DESC"] = JsonSerializer.SerializeToElement(desc);
            }
            if (Get(values, "NF_ACTIVE")?.ToString() is { } active && active is not ("0" or "1")) throw new BadRequestException("Active must be 1 (Yes) or 0 (No).");
            // HR4U finds the department by its name, so the name must be unique.
            if (Get(values, "NF_FUNCTION_HRNM")?.ToString()?.Trim() is { Length: > 0 } name && Convert.ToInt32(await db.ExecuteScalarAsync(
                    "SELECT COUNT(1) FROM NFA_FUNCTIONS WHERE NF_ACTIVE = 1 AND NF_CODE <> @Id AND LTRIM(RTRIM(CAST(NF_FUNCTION_HRNM AS NVARCHAR(250)))) = @Name", new { Id = id ?? 0, Name = name }, ct: ct) ?? 0) > 0)
                throw new ConflictException($"The department '{name}' exists already.");
        }
        if (d.Key == "hr4u-recipients" && Get(values, "NHR_MAIL")?.ToString()?.Trim() is { } mail && !(System.Net.Mail.MailAddress.TryCreate(mail, out var a) && a.Address == mail))
            throw new BadRequestException("Please enter a valid e-mail address.");
    }

    // ---- helpers -----------------------------------------------------------

    private static MasterTableDef Def(string key) =>
        MasterTableDef.All.TryGetValue(key, out var d) ? d : throw new NotFoundException("Unknown master table.");

    private static JsonElement? Get(Dictionary<string, JsonElement> v, string name) =>
        v.TryGetValue(name, out var e) && e.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined ? e : null;

    /// <summary>Convert a JSON value to the column's CLR type, enforcing length. Returns null for empty / missing.</summary>
    private static object? Coerce(MasterTableDef d, MasterColumn c, JsonElement? e)
    {
        if (e is null) return null;
        var el = e.Value;
        switch (c.Type)
        {
            case "int":
            case "decimal":
                if (el.ValueKind == JsonValueKind.Number) return c.Type == "int" ? el.GetInt64() : el.GetDecimal();
                var s0 = el.ToString()?.Trim();
                if (string.IsNullOrEmpty(s0)) return null;
                if (c.Type == "int" && long.TryParse(s0, out var l)) return l;
                if (c.Type == "decimal" && decimal.TryParse(s0, out var dec)) return dec;
                throw new BadRequestException($"{c.Label} must be a number.");
            default: // text / memo
                var s = el.ValueKind == JsonValueKind.String ? el.GetString() : el.ToString();
                // Plain text only – except the mail body, which is HTML written by an administrator.
                s = (c.Name == "NMT_MAIL_BODY" ? s : PlainText.Clean(s))?.Trim();
                if (string.IsNullOrEmpty(s)) return null;
                if (c.MaxLen > 0 && s.Length > c.MaxLen) throw new BadRequestException($"{c.Label} cannot exceed {c.MaxLen} characters.");
                return s;
        }
    }

    private static string AuditValue(string col) => col.EndsWith("DATE") ? "GETDATE()" : "@by";

    /// <summary>Bracket-quote a whitelisted identifier. Values never flow here; identifiers come only from MasterTableDef.</summary>
    private static string Q(string id)
    {
        foreach (var ch in id) if (!(char.IsLetterOrDigit(ch) || ch == '_')) throw new InvalidOperationException("Invalid identifier.");
        return "[" + id + "]";
    }
}
