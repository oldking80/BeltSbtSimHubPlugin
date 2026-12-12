using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace BeltSbtSimHubPlugin
{
    // Names are learned from SimHub at runtime. Only recognised class patterns
    // are classified automatically; unknown/empty values use Predefinito.
    public static class ProfileResolver
    {
        public const string Default = "Predefinito";
        public static readonly string[] Categories = { "Automatico", "GT", "Prototipo", "Formula", "Turismo", "Altro" };

        public static string Normalize(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            var decomposed = value.Normalize(NormalizationForm.FormD);
            var builder = new StringBuilder();
            foreach (char c in decomposed)
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                    builder.Append(char.IsLetterOrDigit(c) ? char.ToUpperInvariant(c) : ' ');
            string normalized = Regex.Replace(builder.ToString(), @"\s+", " ").Trim();
            normalized = Regex.Replace(normalized, @"\b(GT|LMP) ([1-4])\b", "$1$2");
            normalized = Regex.Replace(normalized, @"\bGT E\b", "GTE");
            normalized = Regex.Replace(normalized, @"\bLMD H\b", "LMDH");
            normalized = Regex.Replace(normalized, @"\bLMP H\b", "LMPH");
            return normalized;
        }

        public static string DetectCategory(string raw)
        {
            var n = Normalize(raw);
            if (n.Length == 0) return Default;
            if (Regex.IsMatch(n, @"(^| )(GT1|GT2|GTE|GT3|GT4)( |$)")) return "GT";
            if (Regex.IsMatch(n, @"(^| )(LMP1|LMP2|LMP3|LMDH|LMPH)( |$)")) return "Prototipo";
            if (n.Contains("FORMULA")) return "Formula";
            if (n.Contains("TOURING") || n.Contains("TURISMO") || n.Contains("STOCK CAR")) return "Turismo";
            return Default;
        }

        public static ResolvedProfile Resolve(SbtPluginSettings settings, string rawClass)
        {
            string detected = DetectCategory(rawClass);
            string manual = settings.ManualCategory;
            string category = !string.IsNullOrWhiteSpace(manual) && manual != "Automatico" ? manual : detected;
            string key = Normalize(rawClass);
            var result = new ResolvedProfile
            {
                RawClass = rawClass ?? "",
                Category = category,
                ClassKey = category == Default ? "" : key,
                AppliedName = Default,
                SurgeMaxG = settings.SurgeMaxG,
                SwayMaxG = settings.SwayMaxG,
                HeaveMaxG = settings.HeaveMaxG
            };
            if (category == Default) return result;
            var profiles = settings.Profiles;
            if (profiles == null) return result;
            var parent = profiles.FirstOrDefault(p => p.Category == category && string.IsNullOrEmpty(p.ClassKey));
            Apply(result, parent);
            if (HasOverride(parent)) result.AppliedName = category;
            var child = profiles.FirstOrDefault(p => p.Category == category && p.ClassKey == key);
            Apply(result, child);
            if (key.Length > 0 && HasOverride(child)) result.AppliedName = category + " / " + rawClass;
            return result;
        }

        private static bool HasOverride(ProfileOverride p) =>
            p != null && (p.SurgeMaxG.HasValue || p.SwayMaxG.HasValue || p.HeaveMaxG.HasValue);

        private static void Apply(ResolvedProfile result, ProfileOverride profile)
        {
            if (profile == null) return;
            if (profile.SurgeMaxG.HasValue) result.SurgeMaxG = profile.SurgeMaxG.Value;
            if (profile.SwayMaxG.HasValue) result.SwayMaxG = profile.SwayMaxG.Value;
            if (profile.HeaveMaxG.HasValue) result.HeaveMaxG = profile.HeaveMaxG.Value;
        }
    }

    public sealed class ResolvedProfile
    {
        public string RawClass { get; set; }
        public string Category { get; set; }
        public string ClassKey { get; set; }
        public float SurgeMaxG { get; set; }
        public float SwayMaxG { get; set; }
        public float HeaveMaxG { get; set; }
        public string AppliedName { get; set; }
    }
}
