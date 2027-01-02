namespace Relatude.DB.Agents.App;

public sealed class AgentsOptions {
    /// <summary>Where the MCP server answers; null is /mcp below the database's admin UI: /relatude.db/mcp.</summary>
    public string? Path { get; set; }
    /// <summary>How long a tool waits for a database that is opening before it says so.</summary>
    public TimeSpan WaitForDatabase { get; set; } = TimeSpan.FromSeconds(10);
    /// <summary>How long a query may run.</summary>
    public TimeSpan QueryTimeout { get; set; } = TimeSpan.FromSeconds(30);
}
