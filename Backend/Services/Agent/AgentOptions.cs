namespace NFA.Api.Services.Agent
{
    public sealed class AgentOptions
    {
        public const string Section = "Agent";

        public bool Enabled { get; set; }
        /// <summary>web.config: Agent__ReadOnly. true (also when it is missing): only SELECT statements reach the database, and a request to change data is refused.</summary>
        public bool ReadOnly { get; set; } = true;
        /// <summary>web.config: Agent__BlockedCommands. Commands that are not allowed, separated by commas. Empty = <see cref="AgentReadOnlyDb.DefaultBlocked"/>.</summary>
        public string BlockedCommands { get; set; } = string.Empty;
        public AgentLlmOptions Llm { get; set; } = new();
        public int MaxChatRows { get; set; } = 50;
        public int MaxExportRows { get; set; } = 5000;
        public string ExportFolder { get; set; } = string.Empty;
        public byte ExportTtlMinutes { get; set; }
    }
}
