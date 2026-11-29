// ★ v0.5.0 audit (Batch 5 — UI-01, UI-02): unit tests for settings numeric sanitization, effective heal spell
// threshold parity, and atomic settings.json writing.
using System;
using System.IO;
using CompanionAI_Pathfinder.Settings;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public class AuditV050Batch5Tests
    {
        [Theory]
        [InlineData(float.NaN, SettingsSanitizer.DefaultDecisionInterval)]
        [InlineData(float.PositiveInfinity, SettingsSanitizer.DefaultDecisionInterval)]
        [InlineData(float.NegativeInfinity, SettingsSanitizer.DefaultDecisionInterval)]
        [InlineData(-5f, SettingsSanitizer.MinDecisionInterval)]
        [InlineData(0f, SettingsSanitizer.MinDecisionInterval)]
        [InlineData(0.2f, 0.2f)]
        [InlineData(0.75f, 0.75f)]
        [InlineData(2.0f, 2.0f)]
        [InlineData(99f, SettingsSanitizer.MaxDecisionInterval)]
        public void Ui01_ClampDecisionInterval_GuardsNaNInfinityAndRange(float raw, float expected)
        {
            Assert.Equal(expected, SettingsSanitizer.ClampDecisionInterval(raw), 4);
        }

        [Theory]
        [InlineData(-100, SettingsSanitizer.MinPotionHealPercent)]
        [InlineData(0, SettingsSanitizer.MinPotionHealPercent)]
        [InlineData(10, 10)]
        [InlineData(50, 50)]
        [InlineData(90, 90)]
        [InlineData(250, SettingsSanitizer.MaxPotionHealPercent)]
        public void Ui01_ClampPotionHealThreshold_StaysWithinUiBounds(int raw, int expected)
        {
            Assert.Equal(expected, SettingsSanitizer.ClampPotionHealThreshold(raw));
        }

        [Theory]
        [InlineData(-50, SettingsSanitizer.MinHealAtHpPercent)]
        [InlineData(0, SettingsSanitizer.MinHealAtHpPercent)]
        [InlineData(5, 5)]
        [InlineData(30, 30)]
        [InlineData(80, 80)]
        [InlineData(150, SettingsSanitizer.MaxHealAtHpPercent)]
        public void Ui01_ClampHealAtHpPercent_StaysWithinUiBounds(int raw, int expected)
        {
            Assert.Equal(expected, SettingsSanitizer.ClampHealAtHpPercent(raw));
        }

        [Fact]
        public void Ui02_EffectiveHealSpellThresholdPercent_MatchesBookCopyRulesExactly()
        {
            // Every valid slider value [5..80] must display the exact spell/scroll/wand threshold used by BookCopyRules.
            Assert.Equal(35, SettingsSanitizer.EffectiveHealSpellThresholdPercent(5));
            Assert.Equal(35, SettingsSanitizer.EffectiveHealSpellThresholdPercent(15));
            Assert.Equal(50, SettingsSanitizer.EffectiveHealSpellThresholdPercent(30));
            Assert.Equal(100, SettingsSanitizer.EffectiveHealSpellThresholdPercent(80));

            for (int v = SettingsSanitizer.MinHealAtHpPercent; v <= SettingsSanitizer.MaxHealAtHpPercent; v++)
            {
                int uiPct = SettingsSanitizer.EffectiveHealSpellThresholdPercent(v);
                float engineFrac = BookCopyRules.HealThresholdFraction(isPotion: false, potionHealThresholdPercent: 50, healAtHpPercent: v);
                Assert.Equal((int)Math.Round(engineFrac * 100f), uiPct);
                Assert.InRange(uiPct, 35, 100);
            }
        }

        [Fact]
        public void Ui01_WriteAtomicText_CreatesReplacesAndLeavesNoTempFile()
        {
            string dir = Path.Combine(Path.GetTempPath(), "facc_audit_b5_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string target = Path.Combine(dir, "settings.json");
                SettingsSanitizer.WriteAtomicText(target, "{\"v\":1}");
                Assert.True(File.Exists(target));
                Assert.False(File.Exists(target + ".tmp"));
                Assert.Equal("{\"v\":1}", File.ReadAllText(target));

                SettingsSanitizer.WriteAtomicText(target, "{\"v\":2,\"name\":\"Seelah\"}");
                Assert.True(File.Exists(target));
                Assert.False(File.Exists(target + ".tmp"));
                Assert.Equal("{\"v\":2,\"name\":\"Seelah\"}", File.ReadAllText(target));
            }
            finally
            {
                try { Directory.Delete(dir, recursive: true); } catch { }
            }
        }
    }
}
