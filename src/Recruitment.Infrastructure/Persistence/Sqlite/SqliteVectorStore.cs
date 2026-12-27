using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Recruitment.Application.Abstractions.Search;
using Recruitment.Domain.Enums;

namespace Recruitment.Infrastructure.Persistence.Sqlite;

/// <summary>
/// Durable SQLite-backed vector store for local development. Persists embeddings as raw float
/// byte arrays and performs cosine-similarity search on load.
/// </summary>
public class SqliteVectorStore : IVectorStore
{
    private readonly IDbContextFactory<RecruitmentDbContext> _dbFactory;

    public SqliteVectorStore(IDbContextFactory<RecruitmentDbContext> dbFactory) => _dbFactory = dbFactory;

    public async Task UpsertAsync(VectorRecord record, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        await UpsertRowAsync(db, record, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task UpsertBatchAsync(IReadOnlyList<VectorRecord> records, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        foreach (var record in records)
        {
            await UpsertRowAsync(db, record, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var existing = await db.VectorRecords.FindAsync(new object[] { id }, cancellationToken);
        if (existing is not null)
        {
            db.VectorRecords.Remove(existing);
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<IReadOnlyList<VectorSearchResult>> SearchAsync(
        ReadOnlyMemory<float> queryEmbedding,
        int topK = 5,
        DocumentCategory? categoryFilter = null,
        CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        IQueryable<VectorRecordRow> query = db.VectorRecords.AsNoTracking();
        if (categoryFilter is { } cat)
        {
            var catStr = cat.ToString();
            query = query.Where(x => x.Category == catStr);
        }

        var rows = await query.ToListAsync(cancellationToken);
        return rows
            .Select(r =>
            {
                var cat = Enum.TryParse<DocumentCategory>(r.Category, true, out var parsed)
                    ? parsed
                    : DocumentCategory.CandidateResume;
                var vec = BytesToFloats(r.EmbeddingBytes);
                return new VectorSearchResult(r.Id, r.Content, r.SourceName, CosineSimilarity(queryEmbedding.Span, vec), cat);
            })
            .OrderByDescending(x => x.Score)
            .Take(topK)
            .ToList();
    }

    private static async Task UpsertRowAsync(RecruitmentDbContext db, VectorRecord record, CancellationToken ct)
    {
        var row = new VectorRecordRow
        {
            Id = record.Id,
            Content = record.Content,
            SourceName = record.SourceName,
            Category = record.Category.ToString(),
            EmbeddingBytes = FloatsToBytes(record.Embedding),
            MetadataJson = JsonSerializer.Serialize(record.Metadata)
        };

        var existing = await db.VectorRecords.FindAsync(new object[] { row.Id }, ct);
        if (existing is null)
        {
            db.VectorRecords.Add(row);
        }
        else
        {
            db.Entry(existing).CurrentValues.SetValues(row);
        }
    }

    private static byte[] FloatsToBytes(ReadOnlyMemory<float> values) =>
        MemoryMarshal.AsBytes(values.Span).ToArray();

    private static ReadOnlySpan<float> BytesToFloats(byte[] bytes) =>
        MemoryMarshal.Cast<byte, float>(bytes);

    private static double CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length == 0 || b.Length == 0 || a.Length != b.Length)
        {
            return 0;
        }

        double dot = 0, magA = 0, magB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            magA += a[i] * a[i];
            magB += b[i] * b[i];
        }

        return (magA == 0 || magB == 0) ? 0 : dot / (Math.Sqrt(magA) * Math.Sqrt(magB));
    }
}
