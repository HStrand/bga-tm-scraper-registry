using System;
using System.Threading.Tasks;
using BgaTmScraperRegistry.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.WebJobs;
using Microsoft.Azure.WebJobs.Extensions.Http;
using Microsoft.Extensions.Logging;

namespace BgaTmScraperRegistry
{
    /// <summary>
    /// Where to download the weekly archive of all game logs: its name, size, build time and a link
    /// straight to blob storage, valid for a day. Read-only.
    /// </summary>
    public static class GetGameLogsArchiveFunction
    {
        private static readonly TimeSpan LinkLifetime = TimeSpan.FromHours(24);

        [FunctionName("GetGameLogsArchive")]
        public static async Task<IActionResult> Run(
            [HttpTrigger(AuthorizationLevel.Function, "get", Route = "game-logs-archive")] HttpRequest req,
            ILogger log)
        {
            try
            {
                var blobConnectionString = Environment.GetEnvironmentVariable("BlobStorageConnectionString");
                if (string.IsNullOrEmpty(blobConnectionString))
                {
                    log.LogError("BlobStorageConnectionString environment variable is not set");
                    return new StatusCodeResult(500);
                }

                var archive = await new BlobStorageService(blobConnectionString, log).GetLatestGameLogsArchiveAsync(LinkLifetime);
                if (archive == null)
                {
                    return new NotFoundObjectResult(new { success = false, error = "No game logs archive found" });
                }

                return new OkObjectResult(new
                {
                    success = true,
                    fileName = archive.FileName,
                    sizeInBytes = archive.SizeInBytes,
                    createdAt = archive.CreatedAt,
                    downloadUrl = archive.DownloadUrl,
                    expiresAt = archive.ExpiresAt
                });
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error occurred while finding the game logs archive");
                return new StatusCodeResult(500);
            }
        }
    }
}
