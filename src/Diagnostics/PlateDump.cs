using EFT;
using UnityEngine;

namespace PlatesOverhaul.Diagnostics
{
    // Formatting helpers for the hit logging patches.
    internal static class PlateDump
    {
        public static string Describe(Player player)
        {
            if (player == null) return "<null player>";
            string kind = player.IsYourPlayer ? "LOCAL" : (player.IsAI ? "BOT" : "OTHER");
            return $"{kind} '{player.Profile?.Nickname}' ({player.ProfileId})";
        }

        public static string F(Vector3 v) => $"({v.x:F4}, {v.y:F4}, {v.z:F4})";
    }
}
