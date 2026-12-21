namespace NFA.Api.Services.Agent
{
    public sealed class AgentLlmOptions
    {
        public string Endpoint { get; set; } = string.Empty;
        public byte TimeoutSeconds { get; set; }
        public string Deployment { get; set; } = string.Empty;
        public bool IsEnabled { get; set; }
        public string ApiVersion { get; set; } = string.Empty;
        public string ApiKey { get; set; } = string.Empty;
    }
}
