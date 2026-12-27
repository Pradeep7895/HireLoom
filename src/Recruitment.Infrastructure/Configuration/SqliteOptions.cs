namespace Recruitment.Infrastructure.Configuration;

/// <summary>
/// Local durable persistence using EF Core + SQLite.
/// Leave <see cref="ConnectionString"/> blank to fall back to in-memory stores.
/// </summary>
public class SqliteOptions
{
    public const string SectionName = "Sqlite";

    /// <summary>e.g. "Data Source=App_Data/recruitment.db".</summary>
    public string ConnectionString { get; set; } = string.Empty;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ConnectionString);
}
