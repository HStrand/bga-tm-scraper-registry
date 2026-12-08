using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;
using Microsoft.Extensions.Logging;

namespace BgaTmScraperRegistry.Services
{
    public class BlobStorageService
    {
        private readonly BlobServiceClient _blobServiceClient;
        private readonly ILogger _logger;
        private const string ContainerName = "games";
        private const string GameLogsArchivePrefix = "tfmstats-game-logs-";

        public BlobStorageService(string connectionString, ILogger logger)
        {
            _blobServiceClient = new BlobServiceClient(connectionString);
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task<string> UploadGameLogAsync(string playerPerspective, string tableId, string jsonContent)
        {
            try
            {
                // Generate blob path: {player_perspective}/game_{table_id}_{player_perspective}.json
                var blobPath = $"{playerPerspective}/game_{tableId}_{playerPerspective}.json";
                
                _logger.LogInformation($"Uploading game log to blob path: {blobPath}");

                // Get container client
                var containerClient = _blobServiceClient.GetBlobContainerClient(ContainerName);

                // Get blob client
                var blobClient = containerClient.GetBlobClient(blobPath);

                // Convert JSON string to stream
                using var stream = new MemoryStream(Encoding.UTF8.GetBytes(jsonContent));

                // Set content type
                var blobHttpHeaders = new BlobHttpHeaders
                {
                    ContentType = "application/json"
                };

                // Upload the blob (this will overwrite if it already exists)
                await blobClient.UploadAsync(stream, new BlobUploadOptions
                {
                    HttpHeaders = blobHttpHeaders
                });

                _logger.LogInformation($"Successfully uploaded game log to blob path: {blobPath}");
                return blobPath;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error uploading game log for player {playerPerspective}, table {tableId}");
                throw;
            }
        }

        /// <summary>
        /// Writes a StatsDocument to the "stats" container (created on first use). Overwrites.
        /// </summary>
        public async Task<string> UploadStatsDocumentAsync(string blobPath, string jsonContent)
        {
            const string statsContainerName = "stats";
            var containerClient = _blobServiceClient.GetBlobContainerClient(statsContainerName);
            await containerClient.CreateIfNotExistsAsync();
            var blobClient = containerClient.GetBlobClient(blobPath);
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(jsonContent));
            await blobClient.UploadAsync(stream, new BlobUploadOptions
            {
                HttpHeaders = new BlobHttpHeaders { ContentType = "application/json" }
            });
            return $"{statsContainerName}/{blobPath}";
        }

        /// <summary>
        /// Stores a gzipped replay page as replays/replay_{tableId}.html.gz (one per table; the
        /// container is created on first use). Overwrites, so the newest capture wins.
        /// </summary>
        public async Task<string> UploadReplayHtmlAsync(int tableId, byte[] gzipContent, IDictionary<string, string> metadata)
        {
            const string replaysContainerName = "replays";
            var containerClient = _blobServiceClient.GetBlobContainerClient(replaysContainerName);
            await containerClient.CreateIfNotExistsAsync();
            var blobPath = $"replay_{tableId}.html.gz";
            var blobClient = containerClient.GetBlobClient(blobPath);
            using var stream = new MemoryStream(gzipContent);
            await blobClient.UploadAsync(stream, new BlobUploadOptions
            {
                HttpHeaders = new BlobHttpHeaders
                {
                    ContentType = "text/html; charset=utf-8",
                    ContentEncoding = "gzip"
                },
                Metadata = metadata
            });
            return $"{replaysContainerName}/{blobPath}";
        }

        public async Task<bool> ReplayHtmlExistsAsync(int tableId)
        {
            var containerClient = _blobServiceClient.GetBlobContainerClient("replays");
            var response = await containerClient.GetBlobClient($"replay_{tableId}.html.gz").ExistsAsync();
            return response.Value;
        }

        public async Task<bool> BlobExistsAsync(string playerPerspective, string tableId)
        {
            try
            {
                var blobPath = $"{playerPerspective}/game_{tableId}_{playerPerspective}.json";
                var containerClient = _blobServiceClient.GetBlobContainerClient(ContainerName);
                var blobClient = containerClient.GetBlobClient(blobPath);

                var response = await blobClient.ExistsAsync();
                return response.Value;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error checking if blob exists for player {playerPerspective}, table {tableId}");
                return false;
            }
        }

        public async Task<string> GetBlobContentAsync(string playerPerspective, string tableId)
        {
            try
            {
                var blobPath = $"{playerPerspective}/game_{tableId}_{playerPerspective}.json";
                var containerClient = _blobServiceClient.GetBlobContainerClient(ContainerName);
                var blobClient = containerClient.GetBlobClient(blobPath);

                var response = await blobClient.DownloadContentAsync();
                return response.Value.Content.ToString();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error downloading blob content for player {playerPerspective}, table {tableId}");
                throw;
            }
        }

        public async Task<List<string>> GetAllJsonBlobsAsync()
        {
            try
            {
                var blobPaths = new List<string>();
                var containerClient = _blobServiceClient.GetBlobContainerClient(ContainerName);

                _logger.LogInformation("Listing all JSON blobs in container");

                await foreach (var blobItem in containerClient.GetBlobsAsync())
                {
                    if (blobItem.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    {
                        blobPaths.Add(blobItem.Name);
                    }
                }

                _logger.LogInformation($"Found {blobPaths.Count} JSON blobs");
                return blobPaths;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error listing JSON blobs");
                throw;
            }
        }

        public async Task<Stream> DownloadBlobAsStreamAsync(string blobPath)
        {
            try
            {
                var containerClient = _blobServiceClient.GetBlobContainerClient(ContainerName);
                var blobClient = containerClient.GetBlobClient(blobPath);

                var response = await blobClient.DownloadStreamingAsync();
                return response.Value.Content;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error downloading blob as stream: {blobPath}");
                throw;
            }
        }

        public async Task<string> UploadZipArchiveAsync(Stream zipStream, string fileName)
        {
            try
            {
                const string archiveContainerName = "archives";
                
                _logger.LogInformation($"Uploading ZIP archive: {fileName}");

                // Get container client for archives
                var containerClient = _blobServiceClient.GetBlobContainerClient(archiveContainerName);               

                // Get blob client
                var blobClient = containerClient.GetBlobClient(fileName);

                // Set content type
                var blobHttpHeaders = new BlobHttpHeaders
                {
                    ContentType = "application/zip"
                };

                // Reset stream position
                zipStream.Position = 0;

                // Upload the ZIP file
                await blobClient.UploadAsync(zipStream, new BlobUploadOptions
                {
                    HttpHeaders = blobHttpHeaders
                });

                _logger.LogInformation($"Successfully uploaded ZIP archive: {fileName}");
                return $"{archiveContainerName}/{fileName}";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error uploading ZIP archive: {fileName}");
                throw;
            }
        }

        /// <summary>
        /// The newest weekly archive of all game logs (parquet_api/build_games_archive.py writes them as
        /// tfmstats-game-logs-{date}.zip) with a read-only link to it that expires after linkLifetime.
        /// The archive is far too large to pass through a function, so callers download it from storage.
        /// Null when there is none.
        /// </summary>
        public async Task<GameLogsArchive> GetLatestGameLogsArchiveAsync(TimeSpan linkLifetime)
        {
            const string archiveContainerName = "archives";
            var containerClient = _blobServiceClient.GetBlobContainerClient(archiveContainerName);

            BlobItem latest = null;
            await foreach (var blobItem in containerClient.GetBlobsAsync(prefix: GameLogsArchivePrefix))
            {
                if (!blobItem.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // The date in the name sorts as text
                if (latest == null || string.CompareOrdinal(blobItem.Name, latest.Name) > 0)
                {
                    latest = blobItem;
                }
            }

            if (latest == null)
            {
                return null;
            }

            var expiresAt = DateTimeOffset.UtcNow.Add(linkLifetime);
            var sasBuilder = new BlobSasBuilder
            {
                BlobContainerName = archiveContainerName,
                BlobName = latest.Name,
                Resource = "b",
                ExpiresOn = expiresAt,
                Protocol = SasProtocol.Https,
                ContentType = "application/zip",
                ContentDisposition = $"attachment; filename=\"{latest.Name}\""
            };
            sasBuilder.SetPermissions(BlobSasPermissions.Read);

            return new GameLogsArchive
            {
                FileName = latest.Name,
                SizeInBytes = latest.Properties.ContentLength ?? 0,
                CreatedAt = ArchiveDate(latest.Name) ?? latest.Properties.LastModified,
                DownloadUrl = containerClient.GetBlobClient(latest.Name).GenerateSasUri(sasBuilder).ToString(),
                ExpiresAt = expiresAt
            };
        }

        // The day the build started, from the name: logs stored later are not in the archive. The
        // blob's own timestamp is later (the build takes hours) and changes if the blob is copied.
        private static DateTimeOffset? ArchiveDate(string fileName)
        {
            var datePart = fileName.Substring(GameLogsArchivePrefix.Length).Split('.')[0];
            return DateTimeOffset.TryParseExact(datePart, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var date)
                ? date
                : (DateTimeOffset?)null;
        }

        public async Task<string> GetLatestZipArchiveAsync()
        {
            try
            {
                const string archiveContainerName = "archives";
                var containerClient = _blobServiceClient.GetBlobContainerClient(archiveContainerName);

                _logger.LogInformation("Finding latest ZIP archive");

                var zipFiles = new List<string>();

                await foreach (var blobItem in containerClient.GetBlobsAsync())
                {
                    if (blobItem.Name.StartsWith("game-logs-archive-") && 
                        blobItem.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        zipFiles.Add(blobItem.Name);
                    }
                }

                if (zipFiles.Count == 0)
                {
                    _logger.LogWarning("No ZIP archives found");
                    return null;
                }

                // Sort by filename (which contains timestamp) to get the latest
                zipFiles.Sort();
                var latestZip = zipFiles[zipFiles.Count - 1];

                _logger.LogInformation($"Latest ZIP archive found: {latestZip}");
                return latestZip;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error finding latest ZIP archive");
                throw;
            }
        }

        public async Task<Stream> DownloadZipArchiveAsStreamAsync(string fileName)
        {
            try
            {
                const string archiveContainerName = "archives";
                var containerClient = _blobServiceClient.GetBlobContainerClient(archiveContainerName);
                var blobClient = containerClient.GetBlobClient(fileName);

                _logger.LogInformation($"Downloading ZIP archive: {fileName}");

                var response = await blobClient.DownloadStreamingAsync();
                return response.Value.Content;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error downloading ZIP archive: {fileName}");
                throw;
            }
        }

        public async Task<long> GetZipArchiveSizeAsync(string fileName)
        {
            try
            {
                const string archiveContainerName = "archives";
                var containerClient = _blobServiceClient.GetBlobContainerClient(archiveContainerName);
                var blobClient = containerClient.GetBlobClient(fileName);

                _logger.LogInformation($"Getting size of ZIP archive: {fileName}");

                var properties = await blobClient.GetPropertiesAsync();
                var sizeInBytes = properties.Value.ContentLength;

                _logger.LogInformation($"ZIP archive {fileName} size: {sizeInBytes} bytes");
                return sizeInBytes;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error getting ZIP archive size: {fileName}");
                throw;
            }
        }
    }

    public class GameLogsArchive
    {
        public string FileName { get; set; }
        public long SizeInBytes { get; set; }
        public DateTimeOffset? CreatedAt { get; set; }
        public string DownloadUrl { get; set; }
        public DateTimeOffset ExpiresAt { get; set; }
    }
}
