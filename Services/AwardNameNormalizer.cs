using System;
using System.Collections.Generic;

namespace BgaTmScraperRegistry.Services
{
    /// <summary>
    /// Award names in a game log's scoring breakdown (player_vp.details.awards) are in the language
    /// of the BGA account that scraped the game when the client is older than the parser fix of
    /// 2026-11-27 (bga-tm-scraper 9a0a532): "Potentat ziemski", "Pankkiiri". The funding record in
    /// the same log (game_state.awards, move descriptions) is always English. This maps the
    /// translated names back, so the award rows carry one name per award and find their funding.
    ///
    /// Every entry was confirmed against stored logs: in each game checked, the mapped names of the
    /// breakdown are exactly the awards of the funding record. A name not listed here is returned
    /// unchanged; add the language when one shows up in gameplayerawards.
    /// </summary>
    public static class AwardNameNormalizer
    {
        private static readonly Dictionary<string, string> AwardNameDictionary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Polish
            { "Potentat ziemski", "Landlord" },
            { "Naukowiec", "Scientist" },
            { "Górnik", "Miner" },
            { "Magnat cieplny", "Thermalist" },
            { "Bankier", "Banker" },
            { "Kultywator", "Cultivator" },
            { "Ekscentryk", "Eccentric" },
            { "Wykonawca", "Contractor" },
            { "Kosmiczny baron", "Space Baron" },
            { "Magnat", "Magnate" },
            { "Dobroczyńca", "Benefactor" },
            { "Deweloper", "Estate Dealer" },
            { "Projektant krajobrazu", "Landscaper" },
            { "Kowal", "Blacksmith" },
            { "Celebryta", "Celebrity" },
            { "Podróżnik", "Traveller" },
            { "Przemysłowiec", "Industrialist" },
            { "Góral", "Highlander" },
            { "Promotor", "Promoter" },
            { "Osadnik pustyni", "Desert Settler" },

            // Finnish
            { "Maanomistaja", "Landlord" },
            { "Tutkija", "Scientist" },
            { "Mainari", "Miner" },
            { "Lämmittäjä", "Thermalist" },
            { "Pankkiiri", "Banker" },
            { "Viljelijä", "Cultivator" },
            { "Eksentrikko", "Eccentric" },
            { "Urakoitsija", "Contractor" },
            { "Avaruusparoni", "Space Baron" },
            { "Mahtimies", "Magnate" },
        };

        /// <summary>The English award name, or the name unchanged when it is not a known translation.</summary>
        public static string Normalize(string awardName)
        {
            if (string.IsNullOrWhiteSpace(awardName)) return awardName;
            var trimmed = awardName.Trim();
            return AwardNameDictionary.TryGetValue(trimmed, out var english) ? english : trimmed;
        }

        /// <summary>
        /// A player's award entries keyed by English name. If a log somehow holds an award under
        /// both names, the entry already in English wins.
        /// </summary>
        public static Dictionary<string, T> NormalizeKeys<T>(IDictionary<string, T> awards)
        {
            var result = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
            if (awards == null) return result;
            foreach (var entry in awards)
            {
                if (string.IsNullOrWhiteSpace(entry.Key)) continue;
                var english = Normalize(entry.Key);
                var isOriginal = string.Equals(english, entry.Key.Trim(), StringComparison.OrdinalIgnoreCase);
                if (!result.ContainsKey(english) || isOriginal) result[english] = entry.Value;
            }
            return result;
        }
    }
}
