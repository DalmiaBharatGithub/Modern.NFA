namespace NFA.Api.Services.Agent
{
    public sealed class AgentOptions
    {
        public const string Section = "Agent";

        public bool Enabled { get; set; }
        public AgentLlmOptions Llm { get; set; } = new();
        public int MaxChatRows { get; set; } = 50;
        public int MaxExportRows { get; set; } = 5000;
        public string ExportFolder { get; set; } = string.Empty;
        public byte ExportTtlMinutes { get; set; }
    }
}
