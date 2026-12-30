using System.Data;
using System.Data.Common;
using System.Text.Json;
using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Services;

/// <summary>
/// Saved templates (NFA_TEMPLATE). A template belongs to the user who saved it and only that user sees it. An ADMIN can publish a
/// template for all users; other users can load it but not change, overwrite or delete it.
/// </summary>
public sealed class TemplateService(IDbExecutor db, IOptions<ApplicationOptions> app, ILogger<TemplateService> logger) : ITemplateService
{
    private const int Personal = 1, Shared = 2;
    private const string Select =
        "SELECT T.NTM_ID, T.NTM_SCREEN, T.NTM_NAME, T.NTM_CONTENT, T.NTM_OWNER, T.NTM_SCOPE, ISNULL((SELECT TOP(1) U.NUM_USER_NAME FROM NFA_USER_MASTER U WHERE U.NUM_USER_ID = T.NTM_OWNER), '') OWNER_NAME " +
        "FROM NFA_TEMPLATE T ";

    private bool IsAdmin(CurrentUser u) => u.UserType == app.Value.AdminUserType;

    public async Task<IReadOnlyList<TemplateDto>> ListAsync(CurrentUser user, string screen, CancellationToken ct) =>
        await db.QueryAsync(Select + "WHERE T.NTM_SCREEN = @S AND (T.NTM_SCOPE = 2 OR T.NTM_OWNER = @Uid) ORDER BY T.NTM_SCOPE DESC, T.NTM_NAME",
            r => Map(r, user), new { S = screen, Uid = user.UserId }, ct: ct);

    public async Task<TemplateDto> SaveAsync(CurrentUser user, TemplateRequest r, CancellationToken ct)
    {
        var name = r.Name.Trim();
        if (name.Length == 0) throw new BadRequestException("Please enter the template name.");
        try { using var _ = JsonDocument.Parse(r.Content); }
        catch (JsonException) { throw new BadRequestException("The template content is not valid."); }
        if (r.Shared && !IsAdmin(user)) throw new ForbiddenException("Only an ADMIN user can create templates for all users.");

        var id = await db.InTransactionAsync(async s =>
        {
            var sameName = await s.QueryAsync(
                Select.Replace("FROM NFA_TEMPLATE T ", "FROM NFA_TEMPLATE T WITH (UPDLOCK, HOLDLOCK) ") + "WHERE T.NTM_SCREEN = @S AND T.NTM_NAME = @N AND (T.NTM_SCOPE = 2 OR T.NTM_OWNER = @Uid)",
                x => (Id: x.Long("NTM_ID"), Scope: x.Int("NTM_SCOPE")), new DbParams().Add("S", r.Screen).Add("N", name, DbType.String, 100).Add("Uid", user.UserId), ct: ct);
            var published = sameName.FirstOrDefault(t => t.Scope == Shared).Id;
            if (published > 0 && !IsAdmin(user))
                throw new ForbiddenException($"'{name}' is a template of the administrator and cannot be overwritten. Please choose another name.");

            long target;
            if (r.Id > 0)
            {
                var existing = await s.QueryFirstOrDefaultAsync("SELECT NTM_ID, NTM_OWNER, NTM_SCOPE FROM NFA_TEMPLATE WHERE NTM_ID = @Id",
                    x => (Id: x.Long("NTM_ID"), Owner: x.Long("NTM_OWNER"), Scope: x.Int("NTM_SCOPE")), new { r.Id }, ct: ct);
                EnsureMayChange(user, existing.Id, existing.Owner, existing.Scope);
                target = existing.Id;
            }
            else
                target = sameName.FirstOrDefault(t => t.Scope == (r.Shared ? Shared : Personal)).Id;

            var p = new DbParams().Add("S", r.Screen).Add("N", name, DbType.String, 100).Add("C", r.Content, DbType.String, -1).Add("Uid", user.UserId)
                .Add("Scope", r.Shared ? Shared : Personal).Add("By", user.UserName).Add("Id", target);
            if (target > 0)
            {
                await s.ExecuteAsync("UPDATE NFA_TEMPLATE SET NTM_NAME = @N, NTM_CONTENT = @C, NTM_SCOPE = @Scope, CH_DATE = GETDATE(), CH_USER = @By WHERE NTM_ID = @Id AND NTM_SCREEN = @S", p, ct: ct);
                return target;
            }
            return Convert.ToInt64(await s.ExecuteScalarAsync(
                "INSERT INTO NFA_TEMPLATE (NTM_SCREEN, NTM_NAME, NTM_CONTENT, NTM_OWNER, NTM_SCOPE, CR_USER) VALUES (@S, @N, @C, @Uid, @Scope, @By); SELECT CAST(SCOPE_IDENTITY() AS BIGINT)", p, ct: ct));
        }, ct: ct);
        logger.LogInformation("Template {Id} ({Scope}) saved by {User}", id, r.Shared ? "all users" : "personal", user.UserId);
        return (await ListAsync(user, r.Screen, ct)).First(t => t.Id == id);
    }

    public async Task DeleteAsync(CurrentUser user, long id, CancellationToken ct)
    {
        var t = await db.QueryFirstOrDefaultAsync("SELECT NTM_ID, NTM_OWNER, NTM_SCOPE FROM NFA_TEMPLATE WHERE NTM_ID = @Id",
            x => (Id: x.Long("NTM_ID"), Owner: x.Long("NTM_OWNER"), Scope: x.Int("NTM_SCOPE")), new { Id = id }, ct: ct);
        EnsureMayChange(user, t.Id, t.Owner, t.Scope);
        await db.ExecuteAsync("DELETE FROM NFA_TEMPLATE WHERE NTM_ID = @Id", new { Id = id }, ct: ct);
        logger.LogInformation("Template {Id} deleted by {User}", id, user.UserId);
    }

    private void EnsureMayChange(CurrentUser user, long id, long owner, int scope)
    {
        if (id == 0 || (scope == Personal && owner != user.UserId)) throw new NotFoundException("Template not found.");
        if (scope == Shared && !IsAdmin(user)) throw new ForbiddenException("Templates published by the administrator are read-only.");
    }

    private TemplateDto Map(DbDataReader r, CurrentUser user)
    {
        var shared = r.Int("NTM_SCOPE") == Shared;
        return new TemplateDto(r.Long("NTM_ID"), r.Str("NTM_SCREEN"), r.Str("NTM_NAME"), r.Str("NTM_CONTENT"), shared, shared ? IsAdmin(user) : r.Long("NTM_OWNER") == user.UserId, r.Str("OWNER_NAME"));
    }
}
