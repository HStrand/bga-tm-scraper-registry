using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BgaTmScraperRegistry.Models;
using BgaTmScraperRegistry.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.WebJobs;
using Microsoft.Azure.WebJobs.Extensions.Http;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;

namespace BgaTmScraperRegistry
{
    /// <summary>
    /// Re-parses the award rows of the given games from their stored logs and replaces them, for
    /// games stored with award names in the scraping account's language (see AwardNameNormalizer).
    ///
    /// POST a JSON array of TableIds (at most 500), or GET with tableIds=1,2,3. dryRun=1 reads and
    /// parses only and writes nothing. Otherwise every game gets a stats document holding only the
    /// gameplayerawards table, which the nightly parquet fold applies as a full replace of the
    /// game's award rows. Nothing is written to SQL. Idempotent. The worklist comes from parquet
    /// (gameplayerawards rows whose Award is not an English name).
    /// </summary>
    public static class BackfillAwardNamesFunction
    {
        [FunctionName("BackfillAwardNames")]
        public static async Task<IActionResult> Run(
            [HttpTrigger(AuthorizationLevel.Function, "get", "post", Route = "backfill-award-names")] HttpRequest req,
            ILogger log)
        {
            var sqlConnectionString = Environment.GetEnvironmentVariable("SqlConnectionString");
            var blobConnectionString = Environment.GetEnvironmentVariable("BlobStorageConnectionString");
            if (string.IsNullOrWhiteSpace(sqlConnectionString) || string.IsNullOrWhiteSpace(blobConnectionString))
            {
                log.LogError("SqlConnectionString or BlobStorageConnectionString is not set");
                return new StatusCodeResult(500);
            }

            var tableIds = new List<int>();
            foreach (var part in (req.Query["tableIds"].FirstOrDefault() ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (int.TryParse(part.Trim(), out var id)) tableIds.Add(id);
            }
            if (HttpMethods.IsPost(req.Method))
            {
                var body = await new StreamReader(req.Body).ReadToEndAsync();
                if (!string.IsNullOrWhiteSpace(body)) tableIds.AddRange(JsonConvert.DeserializeObject<List<int>>(body) ?? new List<int>());
            }
            tableIds = tableIds.Distinct().ToList();
            if (tableIds.Count == 0 || tableIds.Count > 500)
            {
                return new BadRequestObjectResult("Give 1 to 500 TableIds: a JSON array in the body, or tableIds=1,2,3.");
            }
            var dryRun = new[] { "1", "true" }.Contains(req.Query["dryRun"].FirstOrDefault()?.ToLowerInvariant());

            var dbService = new GameDatabaseService(sqlConnectionString, log);
            var blobService = new BlobStorageService(blobConnectionString, log);
            var parser = new GameLogDataParser();

            var worklist = await dbService.GetLastScrapedPerspectivesAsync(tableIds);
            var found = new HashSet<int>(worklist.Select(w => w.TableId));
            var failures = new List<object>();
            foreach (var id in tableIds.Where(id => !found.Contains(id)))
            {
                failures.Add(new { TableId = id, reason = "no_scraped_game" });
            }

            int processed = 0, rowsWritten = 0;
            var games = new List<object>();
            foreach (var item in worklist)
            {
                var perspective = item.PlayerId.ToString();
                try
                {
                    var json = await blobService.GetBlobContentAsync(perspective, item.TableId.ToString());
                    var gameLogData = JsonConvert.DeserializeObject<GameLogData>(json);
                    if (gameLogData == null)
                    {
                        failures.Add(new { item.TableId, reason = "deserialized_null" });
                        continue;
                    }
                    var awards = parser.ParseGamePlayerAwards(gameLogData);
                    if (awards.Count == 0)
                    {
                        failures.Add(new { item.TableId, reason = "no_award_rows" });
                        continue;
                    }
                    games.Add(new
                    {
                        item.TableId,
                        rows = awards.Count,
                        awards = awards.Select(a => a.Award).Distinct().OrderBy(a => a).ToList(),
                        unfunded = awards.Count(a => a.FundedBy == 0),
                    });

                    if (!dryRun)
                    {
                        var document = new StatsDocument
                        {
                            TableId = item.TableId,
                            PlayerPerspective = gameLogData.PlayerPerspective,
                            WrittenAt = DateTime.UtcNow,
                            ScraperVersion = gameLogData.Metadata?.ScraperVersion,
                            Tables = new Dictionary<string, object> { ["gameplayerawards"] = awards }
                        };
                        // Own blob name, so a full document for the same game written the same day is not overwritten.
                        var blobPath = document.BlobPath().Replace(".json", "_awards.json");
                        await blobService.UploadStatsDocumentAsync(blobPath, document.ToJson());
                    }
                    processed++;
                    rowsWritten += awards.Count;
                }
                catch (Exception ex)
                {
                    log.LogError(ex, $"BackfillAwardNames failed for TableId={item.TableId}, perspective={perspective}");
                    failures.Add(new { item.TableId, reason = ex.GetType().Name, error = ex.Message });
                }
            }

            log.LogInformation($"BackfillAwardNames: dryRun={dryRun}, requested={tableIds.Count}, processed={processed}, rows={rowsWritten}, failures={failures.Count}");
            return new OkObjectResult(new { dryRun, requested = tableIds.Count, processed, rowsWritten, failures, games });
        }
    }
}
