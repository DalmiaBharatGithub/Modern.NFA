using NFA.Api.DTOs;
using NFA.Api.Models;
using NFA.Api.Payload;
using NFA.Api.Services.Agent;

namespace NFA.Api.Interfaces;

public interface INafaAgentService
{
    Task<AgentStartDto> StartAsync(CurrentUser user, CancellationToken ct);
    Task<AgentReplyDto> ChatAsync(CurrentUser user, AgentChatRequest request, CancellationToken ct);
    Task<AgentReplyDto> QueryAsync(CurrentUser user, AgentQueryRequest request, CancellationToken ct);
    Task<(byte[] Content, string FileName)> DownloadAsync(CurrentUser user, string exportId, CancellationToken ct);
}

/// <summary>Turns a chat message into an <see cref="AgentInterpretation"/> (built-in parser or a language model).</summary>
public interface IAgentInterpreter
{
    string Name { get; }
    Task<AgentInterpretation?> InterpretAsync(string message, AgentVocabulary vocabulary, DateOnly today, CancellationToken ct);
}

public interface IAgentExportStore
{
    Task<AgentExportDto> SaveAsync(long userId, string fileName, byte[] content, int rows, CancellationToken ct);
    Task<(byte[] Content, string FileName)?> OpenAsync(long userId, string id, CancellationToken ct);
}
