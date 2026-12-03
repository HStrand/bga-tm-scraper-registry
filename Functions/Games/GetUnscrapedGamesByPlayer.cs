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
    /// Read-only: the games registered under a player's perspective whose replay still has to be
    /// scraped, newest first, each in the shape of a game in a replay assignment. Nothing is assigned.
    /// </summary>
    public static class GetUnscrapedGamesByPlayer
    {
        [FunctionName(nameof(GetUnscrapedGamesByPlayer))]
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

                var gameService = new GameDatabaseService(connectionString, log);
                var games = await gameService.GetUnscrapedGamesByPlayerAsync(playerId);

                log.LogInformation($"Player {playerId} has {games.Count} unscraped games");
                return new OkObjectResult(new { playerId, games });
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error in GetUnscrapedGamesByPlayer");
                return new StatusCodeResult(500);
            }
        }
    }
}
