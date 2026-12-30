using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AiCompanion;

/// <summary>Works out which animations a Penumbra mod replaces, from the lists in its folder. Only ever reads. Has no game code in it.</summary>
public static class ModFiles
{
    /// <param name="Keys">The game's own names for them, like "emote/dance01_loop".</param>
    /// <param name="Races">Which bodies the mod has them for, like "c0801".</param>
    /// <param name="AllOff">It has animations, but only in options that aren't picked.</param>
    public sealed record Found(List<string> Keys, HashSet<string> Races, bool AllOff);

    /// <summary>The files an animation is in. The game calls standing and walking something else than its files do.</summary>
    public static IEnumerable<string> Files(string playing)
    {
        yield return playing;
        if (playing.StartsWith("normal/")) yield return "resident/" + playing[7..];
        if (Regex.IsMatch(playing, @"^normal/(?:.*(?:walk|run|move|jog|turn))")) yield return "resident/move";
    }

    /// <summary>Is a file of a mod that animation? Ways to move come in many files, one for each direction.</summary>
    public static bool Same(string key, string file) => key == file || file == "resident/move" && key.StartsWith("resident/move");

    /// <param name="files">The text of meta.json, where newer versions keep everything, or default_mod.json and every group_*.json.</param>
    /// <param name="chosen">Options picked in each group, or null for the mod's own defaults.</param>
    public static Found Animations(IEnumerable<string> files, IReadOnlyDictionary<string, List<string>>? chosen)
    {
        List<string> on = [], all = [];
        var races = new HashSet<string>();
        foreach (var text in files)
        {
            JsonDocument document;
            try { document = JsonDocument.Parse(text.TrimStart('\uFEFF'), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); }
            catch (JsonException) { continue; }
            using (document)
            {
                var file = document.RootElement;
                if (file.ValueKind != JsonValueKind.Object) continue;
                if (file.TryGetProperty("DefaultData", out var always)) Collect(always, true);
                if (file.TryGetProperty("Groups", out var groups) && groups.ValueKind == JsonValueKind.Array)
                    foreach (var group in groups.EnumerateArray()) Group(group);
                Group(file);
            }
        }
        return new Found([.. on.Distinct()], races, on.Count == 0 && all.Count > 0);

        void Group(JsonElement root)
        {
            if (root.ValueKind != JsonValueKind.Object) return;
            {
                var name = Text(root, "Name");
                Collect(root, true);
                if (root.TryGetProperty("Containers", out var containers) && containers.ValueKind == JsonValueKind.Array)
                    foreach (var c in containers.EnumerateArray()) Collect(c, true);
                if (!root.TryGetProperty("Options", out var options) || options.ValueKind != JsonValueKind.Array) return;
                var defaults = root.TryGetProperty("DefaultSettings", out var d) && d.ValueKind == JsonValueKind.Number && d.TryGetUInt64(out var bits) ? bits : 0;
                var many = Text(root, "Type").Equals("Multi", StringComparison.OrdinalIgnoreCase);
                var i = 0;
                foreach (var option in options.EnumerateArray())
                {
                    var picked = chosen != null && chosen.TryGetValue(name, out var names) ? names.Contains(Text(option, "Name"))
                        : many ? i < 64 && (defaults >> i & 1) != 0 : (ulong)i == defaults;
                    Collect(option, picked);
                    i++;
                }
            }
        }

        void Collect(JsonElement from, bool picked)
        {
            if (from.ValueKind != JsonValueKind.Object) return;
            foreach (var part in new[] { "Files", "FileSwaps" })
            {
                if (!from.TryGetProperty(part, out var list) || list.ValueKind != JsonValueKind.Object) continue;
                foreach (var file in list.EnumerateObject())
                {
                    var path = file.Name.Replace('\\', '/').ToLowerInvariant();
                    var animation = Regex.Match(path, @"^chara/human/(c\d{4})/animation/.+?/bt_\w+/(.+)\.pap$");
                    var action = Regex.Match(path, @"^chara/action/(.+)\.tmb$");
                    var key = animation.Success ? animation.Groups[2].Value : action.Success ? action.Groups[1].Value : string.Empty;
                    if (key.Length == 0) continue;
                    all.Add(key);
                    if (!picked) continue;
                    on.Add(key);
                    if (animation.Success) races.Add(animation.Groups[1].Value);
                }
            }
        }

        static string Text(JsonElement e, string property) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : string.Empty;
    }
}
