using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    /// Re-parses the card rows of games with drafting on and replaces them, to remove the phantom
    /// perspective-player row that GameLogDataParser.RecordDraftEventsLegacy used to create for an
    /// opponent's first pick each generation (a card the perspective player never held).
    ///
    /// Query: afterTableId (default 0) and top (default 200, max 2000). Processes the next "top"
    /// draft games in TableId order and returns lastTableId for the next call. Idempotent: every
    /// game gets a stats document holding only the gamecards table (all players), which the nightly
    /// parquet fold applies as a full replace of the game's rows. Nothing is written to SQL.
    /// </summary>
    public static class BackfillDraftPovRowsFunction
    {
        [FunctionName("BackfillDraftPovRows")]
        public static async Task<IActionResult> Run(
            [HttpTrigger(AuthorizationLevel.Function, "get", "post", Route = "backfill-draft-pov-rows")] HttpRequest req,
            ILogger log)
        {
            var sqlConnectionString = Environment.GetEnvironmentVariable("SqlConnectionString");
            var blobConnectionString = Environment.GetEnvironmentVariable("BlobStorageConnectionString");
            if (string.IsNullOrWhiteSpace(sqlConnectionString) || string.IsNullOrWhiteSpace(blobConnectionString))
            {
                log.LogError("SqlConnectionString or BlobStorageConnectionString is not set");
                return new StatusCodeResult(500);
            }

            int.TryParse(req.Query["afterTableId"].FirstOrDefault(), out int afterTableId);
            int top = 200;
            if (int.TryParse(req.Query["top"].FirstOrDefault(), out var topVal) && topVal > 0) top = Math.Min(topVal, 2000);
            // dryRun=1: read and parse only, write nothing; the response lists the row count per game.
            var dryRun = new[] { "1", "true" }.Contains(req.Query["dryRun"].FirstOrDefault()?.ToLowerInvariant());
            var games = new List<object>();

            var dbService = new GameDatabaseService(sqlConnectionString, log);
            var blobService = new BlobStorageService(blobConnectionString, log);
            var parser = new GameLogDataParser();

            var total = Stopwatch.StartNew();
            var worklist = await dbService.GetDraftGamesAfterAsync(afterTableId, top);
            var worklistMs = total.ElapsedMilliseconds;

            int processed = 0, rowsWritten = 0;
            long blobMs = 0, parseMs = 0, docMs = 0;
            int? lastTableId = null;
            var failures = new List<object>();

            foreach (var item in worklist)
            {
                lastTableId = item.TableId;
                var perspective = item.PlayerId.ToString();
                try
                {
                    var sw = Stopwatch.StartNew();
                    var json = await blobService.GetBlobContentAsync(perspective, item.TableId.ToString());
                    blobMs += sw.ElapsedMilliseconds;

                    sw.Restart();
                    var gameLogData = JsonConvert.DeserializeObject<GameLogData>(json);
                    if (gameLogData == null)
                    {
                        failures.Add(new { item.TableId, perspective, reason = "deserialized_null" });
                        continue;
                    }
                    var cards = parser.ParseGameCards(gameLogData);
                    parseMs += sw.ElapsedMilliseconds;
                    if (cards.Count == 0)
                    {
                        failures.Add(new { item.TableId, perspective, reason = "no_cards" });
                        continue;
                    }

                    if (dryRun)
                    {
                        games.Add(new { item.TableId, perspective, rows = cards.Count, players = cards.Select(c => c.PlayerId).Distinct().Count() });
                        processed++;
                        rowsWritten += cards.Count;
                        continue;
                    }

                    sw.Restart();
                    var document = new StatsDocument
                    {
                        TableId = item.TableId,
                        PlayerPerspective = gameLogData.PlayerPerspective,
                        WrittenAt = DateTime.UtcNow,
                        ScraperVersion = gameLogData.Metadata?.ScraperVersion,
                        Tables = new Dictionary<string, object> { ["gamecards"] = cards }
                    };
                    // Own blob name: a full document for the same game written the same day (an upload or
                    // re-upload not yet folded) has the plain name and must not be overwritten by this
                    // gamecards-only one. The fold takes every .json under the day and orders by WrittenAt.
                    var blobPath = document.BlobPath().Replace(".json", "_cards.json");
                    await blobService.UploadStatsDocumentAsync(blobPath, document.ToJson());
                    docMs += sw.ElapsedMilliseconds;

                    processed++;
                    rowsWritten += cards.Count;
                }
                catch (Exception ex)
                {
                    log.LogError(ex, $"BackfillDraftPovRows failed for TableId={item.TableId}, perspective={perspective}");
                    failures.Add(new { item.TableId, perspective, reason = ex.GetType().Name, error = ex.Message });
                }
            }

            var result = new
            {
                afterTableId,
                top,
                dryRun,
                games,
                candidates = worklist.Count,
                processed,
                rowsWritten,
                lastTableId,
                done = worklist.Count < top,
                failures,
                timingsMs = new { total = total.ElapsedMilliseconds, worklist = worklistMs, blob = blobMs, parse = parseMs, document = docMs }
            };
            log.LogInformation($"BackfillDraftPovRows: {JsonConvert.SerializeObject(result)}");
            return new OkObjectResult(result);
        }
    }
}
