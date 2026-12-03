using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.WebJobs;
using Microsoft.Azure.WebJobs.Extensions.Http;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using BgaTmScraperRegistry.Services;

namespace BgaTmScraperRegistry
{
    /// <summary>
    /// Read-only: whether a player is in the Players table. Always answers 200 for a valid id, so a
    /// client can tell "not registered" ({ exists: false }) from a host without this function (404).
    /// </summary>
    public static class GetPlayer
    {
        [FunctionName(nameof(GetPlayer))]
        public static async Task<IActionResult> Run(
            [HttpTrigger(AuthorizationLevel.Function, "get", Route = null)] HttpRequest req,
            ILogger log)
        {
            try
            {
                var connectionString = Environment.GetEnvironmentVariable("SqlConnectionString");
                if (string.IsNullOrEmpty(connectionString))
                {
                    log.LogError("SqlConnectionString environment variable is not set");
                    return new StatusCodeResult(500);
                }

                if (!int.TryParse(req.Query["playerId"], out var playerId) || playerId <= 0)
                {
                    return new BadRequestObjectResult(new { message = "playerId must be a valid positive integer" });
                }

                var playerService = new PlayerDatabaseService(connectionString, log);
                var player = await playerService.GetPlayerAsync(playerId);

                if (player == null)
                {
                    return new OkObjectResult(new { exists = false, playerId });
                }

                return new OkObjectResult(new
                {
                    exists = true,
                    playerId = player.PlayerId,
                    name = player.Name,
                    country = player.Country,
                    elo = player.Elo,
                    updatedAt = player.UpdatedAt
                });
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error in GetPlayer");
                return new StatusCodeResult(500);
            }
        }
    }
}
