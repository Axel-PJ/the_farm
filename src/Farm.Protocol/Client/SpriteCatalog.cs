using Farm.Sim.Content;

namespace Farm.Protocol.Client;

public sealed record SpriteRequirement(string Key, IReadOnlyList<string> Animations);

/// <summary>Énumère les clés de sprite exigées par le contenu et résout la clé visuelle d'une espèce.</summary>
public static class SpriteCatalog
{
    private static readonly IReadOnlyList<string> AnyAnimation = [];
    private static readonly IReadOnlyList<string> BuildingAnimations = ["wall", "roof"];
    private static readonly IReadOnlyList<string> LightAnimations = ["lit", "dim", "out"];
    private static readonly IReadOnlyList<string> RailAnimations = ["idle", "vertical"];

    /// <summary>Toutes les clés de sprite exigées par <paramref name="db"/>, triées par clé (ordre ordinal), sans doublon.</summary>
    public static IReadOnlyList<SpriteRequirement> Required(ContentDatabase db)
    {
        var map = new Dictionary<string, SpriteRequirement>(StringComparer.Ordinal);
        void Add(string key, IReadOnlyList<string>? animations = null) =>
            map.TryAdd(key, new SpriteRequirement(key, animations ?? AnyAnimation));

        foreach (var id in db.Items.Keys) Add($"item/{id}");
        foreach (var id in db.Workstations.Keys) Add($"station/{id}");
        foreach (var id in db.Habitats.Keys) Add($"habitat/{id}");
        foreach (var id in db.ResourceNodes.Keys) Add($"node/{id}");
        foreach (var id in db.Npcs.Keys) Add($"npc/{id}");
        foreach (var id in db.Tools.Keys) Add($"tool/{id}");

        foreach (var crop in db.Crops.Values)
        {
            var anims = new string[Math.Max(0, crop.Stages)];
            for (var i = 0; i < anims.Length; i++) anims[i] = $"stage{i}";
            Add($"crop/{crop.Id}", anims);
        }

        foreach (var id in db.Buildings.Keys)
            Add($"building/{id}", BuildingAnimations);

        foreach (var id in db.Lights.Keys)
            Add($"light/{id}", LightAnimations);

        foreach (var id in db.Livestock.Keys)
            Add($"livestock/{id}");

        foreach (var id in db.Mounts.Keys)
            Add($"mount/{id}");

        foreach (var sp in db.Species.Values)
        {
            Add($"species/{sp.Id}");
            foreach (var stage in sp.Stages)
            {
                if (!string.IsNullOrEmpty(stage.Sprite)) Add($"species/{stage.Sprite}");
                foreach (var branch in stage.Branches)
                    if (!string.IsNullOrEmpty(branch.Sprite)) Add($"species/{branch.Sprite}");
            }
        }

        Add("player/farmer");
        Add("landmark/grove_shrine");
        Add("object/bed");
        foreach (var fo in db.FarmObjects.Values)
            if (fo.Kind is "rail" or "rail_stop") Add($"object/{fo.Id}", RailAnimations);
            else if (fo.Kind is not ("hive" or "tapper" or "bridge" or "drill" or "fish_pond")) Add($"object/{fo.Id}");

        return map.Values.OrderBy(r => r.Key, StringComparer.Ordinal).ToList();
    }

    /// <summary>Résout la clé de sprite d'une espèce à un stade ou une branche donnés.</summary>
    public static string SpeciesKey(ContentDatabase db, string species, string stageId)
    {
        if (!string.IsNullOrEmpty(stageId) && db.Species.TryGetValue(species, out var sp))
        {
            foreach (var stage in sp.Stages)
                if (stage.Id == stageId)
                    return !string.IsNullOrEmpty(stage.Sprite) ? $"species/{stage.Sprite}" : $"species/{species}";

            foreach (var stage in sp.Stages)
                foreach (var branch in stage.Branches)
                    if (branch.Id == stageId)
                        return !string.IsNullOrEmpty(branch.Sprite) ? $"species/{branch.Sprite}" : $"species/{species}";
        }

        return $"species/{species}";
    }
}
