using System.Net;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging;
using Recruitment.Infrastructure.Configuration;

namespace Recruitment.Infrastructure.Persistence;

/// <summary>
/// Thin, reusable wrapper over the Cosmos DB SDK. Any layer that needs durable
/// persistence (user accounts today; chat history / preferences in future) can depend
/// on this abstraction instead of taking a direct dependency on the Cosmos SDK.
/// </summary>
public interface ICosmosDbService
{
    /// <summary>Creates the configured database/containers if they don't already exist. Safe to call on every startup.</summary>
    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task<T?> GetItemAsync<T>(string containerName, string id, string partitionKey, CancellationToken cancellationToken = default) where T : class;

    Task<T> UpsertItemAsync<T>(string containerName, T item, string partitionKey, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<T>> QueryItemsAsync<T>(string containerName, QueryDefinition query, CancellationToken cancellationToken = default);

    Task DeleteItemAsync(string containerName, string id, string partitionKey, CancellationToken cancellationToken = default);
}

/// <summary>Live Cosmos DB persistence backed by the <c>Microsoft.Azure.Cosmos</c> SDK.</summary>
public class CosmosDbService : ICosmosDbService
{
    private readonly CosmosClient _client;
    private readonly CosmosDbOptions _options;
    private readonly ILogger<CosmosDbService> _logger;
    private Database? _database;

    public CosmosDbService(CosmosClient client, CosmosDbOptions options, ILogger<CosmosDbService> logger)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var databaseResponse = await _client.CreateDatabaseIfNotExistsAsync(_options.DatabaseName, cancellationToken: cancellationToken);
            _database = databaseResponse.Database;

            // Partition key is /username: user lookups (login, registration uniqueness checks) are always
            // keyed by username, so point reads (id + partition key) avoid cross-partition fan-out and keep
            // RU cost minimal, while the high cardinality of usernames spreads data evenly across physical partitions.
            await _database.CreateContainerIfNotExistsAsync(_options.UsersContainerName, "/username", cancellationToken: cancellationToken);

            _logger.LogInformation(
                "Cosmos DB initialized: database '{Database}', container '{Container}'.",
                _options.DatabaseName, _options.UsersContainerName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialize Cosmos DB database '{Database}'.", _options.DatabaseName);
            throw;
        }
    }

    public async Task<T?> GetItemAsync<T>(string containerName, string id, string partitionKey, CancellationToken cancellationToken = default) where T : class
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ArgumentException("Document id must be provided.", nameof(id));
        }

        try
        {
            var container = GetContainer(containerName);
            var response = await container.ReadItemAsync<T>(id, new PartitionKey(partitionKey), cancellationToken: cancellationToken);
            return response.Resource;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cosmos DB read failed for container '{Container}', id '{Id}'.", containerName, id);
            throw;
        }
    }

    public async Task<T> UpsertItemAsync<T>(string containerName, T item, string partitionKey, CancellationToken cancellationToken = default)
    {
        if (item is null)
        {
            throw new ArgumentNullException(nameof(item));
        }

        try
        {
            var container = GetContainer(containerName);
            var response = await container.UpsertItemAsync(item, new PartitionKey(partitionKey), cancellationToken: cancellationToken);
            return response.Resource;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cosmos DB upsert failed for container '{Container}'.", containerName);
            throw;
        }
    }

    public async Task<IReadOnlyList<T>> QueryItemsAsync<T>(string containerName, QueryDefinition query, CancellationToken cancellationToken = default)
    {
        try
        {
            var container = GetContainer(containerName);
            var results = new List<T>();
            using var iterator = container.GetItemQueryIterator<T>(query);
            while (iterator.HasMoreResults)
            {
                var page = await iterator.ReadNextAsync(cancellationToken);
                results.AddRange(page);
            }

            return results;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cosmos DB query failed for container '{Container}'.", containerName);
            throw;
        }
    }

    public async Task DeleteItemAsync(string containerName, string id, string partitionKey, CancellationToken cancellationToken = default)
    {
        try
        {
            var container = GetContainer(containerName);
            await container.DeleteItemAsync<object>(id, new PartitionKey(partitionKey), cancellationToken: cancellationToken);
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // Already gone — deletes are idempotent.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cosmos DB delete failed for container '{Container}', id '{Id}'.", containerName, id);
            throw;
        }
    }

    private Container GetContainer(string containerName)
    {
        if (string.IsNullOrWhiteSpace(containerName))
        {
            throw new ArgumentException("Container name must be provided.", nameof(containerName));
        }

        _database ??= _client.GetDatabase(_options.DatabaseName);
        return _database.GetContainer(containerName);
    }
}
