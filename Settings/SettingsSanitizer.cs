// ★ v0.5.0 audit (UI-01, UI-02): pure settings numeric clamping, effective threshold math, and atomic file write helper
// linked into CompanionAI.Tests so settings safety is unit-tested without game assemblies.
using System;
using System.IO;
using System.Text;

namespace CompanionAI_Pathfinder.Settings
{
    public static class SettingsSanitizer
    {
        public const float MinDecisionInterval = 0.2f;
        public const float MaxDecisionInterval = 2.0f;
        public const float DefaultDecisionInterval = 0.3f;

        public const int MinPotionHealPercent = 10;
        public const int MaxPotionHealPercent = 90;
        public const int DefaultPotionHealPercent = 60;

        public const int MinHealAtHpPercent = 5;
        public const int MaxHealAtHpPercent = 80;

        /// <summary>★ v1.0.8: an older file's number, moved to the new default only while it is still the old one.</summary>
        public static int NewPotionDefault(int saved) => saved == 50 ? DefaultPotionHealPercent : saved;
        public static float NewIntervalDefault(float saved) => Math.Abs(saved - 0.5f) < 0.005f ? DefaultDecisionInterval : saved;

        public static float ClampDecisionInterval(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return DefaultDecisionInterval;
            if (value < MinDecisionInterval) return MinDecisionInterval;
            if (value > MaxDecisionInterval) return MaxDecisionInterval;
            return value;
        }

        public static int ClampPotionHealThreshold(int value)
        {
            if (value < MinPotionHealPercent) return MinPotionHealPercent;
            if (value > MaxPotionHealPercent) return MaxPotionHealPercent;
            return value;
        }

        public static AIRole SanitizeRole(AIRole role) =>
            System.Enum.IsDefined(typeof(AIRole), role) ? role : AIRole.DPS;

        public static int ClampHealAtHpPercent(int value)
        {
            if (value < MinHealAtHpPercent) return MinHealAtHpPercent;
            if (value > MaxHealAtHpPercent) return MaxHealAtHpPercent;
            return value;
        }

        /// <summary>
        /// Effective ally HP % below which heal spells, scrolls, and wands fire: value + 20 percentage points, min 35%.
        /// Matches Tactics/BookCopyRules.HealThresholdFraction.
        /// </summary>
        public static int EffectiveHealSpellThresholdPercent(int healAtHpPercent)
        {
            int clamped = ClampHealAtHpPercent(healAtHpPercent);
            int shifted = clamped + 20;
            return shifted < 35 ? 35 : shifted;
        }

        /// <summary>
        /// Writes <paramref name="content"/> to a sibling temporary file and atomically replaces <paramref name="path"/>
        /// so a crash or mid-write interruption cannot truncate settings.json.
        /// </summary>
        /// <summary>
        /// ★ v0.8.0 review2: a settings file saved before <paramref name="key"/> existed (its JSON names no such property).
        /// A default changed by the author is applied once to such a file, as for summon control in v0.3.70; a file that
        /// already names the marker keeps the player's choice.
        /// </summary>
        public static bool SavedBefore(string json, string key) =>
            !string.IsNullOrEmpty(key) && (json == null || json.IndexOf("\"" + key + "\"", System.StringComparison.Ordinal) < 0);

        public static void WriteAtomicText(string path, string content)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("Target path is empty", nameof(path));
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string tmp = path + ".tmp";
            try
            {
                using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
                {
                    writer.Write(content ?? "");
                    writer.Flush();
                    stream.Flush(flushToDisk: true);
                }

                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(tmp, path, destinationBackupFileName: null);
                    }
                    catch (PlatformNotSupportedException)
                    {
                        File.Copy(tmp, path, overwrite: true);
                        File.Delete(tmp);
                    }
                    catch (IOException)
                    {
                        File.Copy(tmp, path, overwrite: true);
                        File.Delete(tmp);
                    }
                }
                else
                {
                    File.Move(tmp, path);
                }
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                throw;
            }
        }
    }
}
