using System.Data.Common;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services.Agent;

/// <summary>
/// The only way from NAFA to the database. It has no method that writes, and every statement is checked before it is sent:
/// one single SELECT, without a command of the block list (web.config: Agent__ReadOnly and Agent__BlockedCommands).
/// </summary>
public sealed class AgentReadOnlyDb(IDbExecutor db, IOptions<AgentOptions> options, ILogger<AgentReadOnlyDb> logger)
{
    public const string DefaultBlocked =
        "INSERT,UPDATE,DELETE,MERGE,TRUNCATE,DROP,ALTER,CREATE,EXEC,EXECUTE,CALL,INTO,GRANT,REVOKE,DENY,BULK,BACKUP,RESTORE,SHUTDOWN,DBCC,OPENROWSET,OPENQUERY,WAITFOR";

    public Task<List<T>> QueryAsync<T>(string sql, Func<DbDataReader, T> map, object? param, CancellationToken ct) =>
        db.QueryAsync(Checked(sql), map, param, ct: ct);

    public Task<object?> ScalarAsync(string sql, object? param, CancellationToken ct) => db.ExecuteScalarAsync(Checked(sql), param, ct: ct);

    private string Checked(string sql)
    {
        if (!options.Value.ReadOnly || Problem(sql, options.Value.BlockedCommands) is not { } problem) return sql;
        logger.LogError("NAFA is read only; the statement was not sent to the database: {Problem}", problem);
        throw new ForbiddenException("NAFA can only read data. This request was not carried out.");
    }

    internal static IReadOnlyList<string> Words(string? blocked) =>
        (string.IsNullOrWhiteSpace(blocked) ? DefaultBlocked : blocked).Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(w => w.ToUpperInvariant()).Distinct().ToList();

    /// <summary>Why a statement is not allowed; null = it only reads.</summary>
    public static string? Problem(string sql, string? blocked)
    {
        // Texts and quoted names are data: a column [UPDATE] or the text 'delete' is not a command.
        var s = Regex.Replace(sql, @"'(?:[^']|'')*'", "''");
        s = Regex.Replace(s, @"\[[^\]]*\]", "X");
        if (s.Contains("--", StringComparison.Ordinal) || s.Contains("/*", StringComparison.Ordinal)) return "comment in the statement";
        if (s.TrimEnd().TrimEnd(';').Contains(';')) return "more than one statement";
        if (!Regex.IsMatch(s, @"^\s*(SELECT|WITH)\b", RegexOptions.IgnoreCase)) return "not a SELECT";
        var words = Regex.Matches(s, @"(?<![@\w])[A-Za-z_]\w*").Select(m => m.Value.ToUpperInvariant()).ToHashSet();
        return Words(blocked).FirstOrDefault(words.Contains);
    }

    private const string Polite = @"^\s*(?:(?:please|pls|kindly|now|nafa|hi|hello|can you|could you|will you|i want to|i need to|you should)[\s,]+)*";

    /// <summary>The message asks to change something: a blocked command as the first word, a word for a change of an NFA, or an SQL statement.</summary>
    public static bool AsksToChange(string message, string? blocked)
    {
        var first = string.Join('|', Words(blocked).Where(w => w != "INTO" && w != "CALL").Select(Regex.Escape));
        return Regex.IsMatch(message, Polite + $@"(?:{first}|modify|remove|approve|reject|cancel|submit)\b(?!\s+(?:list|count|report))", RegexOptions.IgnoreCase)
            || Regex.IsMatch(message, @"\b(?:delete\s+from|insert\s+into|merge\s+into|update\s+\S+\s+set|(?:drop|truncate|alter|create)\s+(?:table|view|procedure|database|index|user|login)|exec(?:ute)?\s+\S+|select\s+.+\s+from)\b", RegexOptions.IgnoreCase | RegexOptions.Singleline);
    }
}
