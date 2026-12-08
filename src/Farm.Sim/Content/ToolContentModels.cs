namespace Farm.Sim.Content;

/// <summary>Cost of upgrading a tool to a tier: items from the player's inventory plus gold from the shared treasury.</summary>
public sealed class ToolUpgradeDef : ContentObject
{
    public List<ItemStackDef> Items { get; set; } = [];
    public long Gold { get; set; }
}

/// <summary>One tool tier (M2 spec §3). <c>shape</c> is the largest area an area tool may act on in one command.</summary>
public sealed class ToolTierDef : ContentObject
{
    public string Id { get; set; } = "";
    /// <summary><c>single</c>, <c>line3</c>, <c>square3</c> or <c>square5</c>.</summary>
    public string Shape { get; set; } = "single";
    public double UseSpeed { get; set; } = 1.0;
    /// <summary>Damage dealt to a resource node per use (axe / pickaxe).</summary>
    public int Power { get; set; } = 1;
    /// <summary>Optional tech flag required in addition to the Smithy (e.g. <c>anvil_installed</c>).</summary>
    public string? RequiresTech { get; set; }
    /// <summary>Cost to upgrade from the previous tier to this one (absent on the starter tier).</summary>
    public ToolUpgradeDef? Upgrade { get; set; }
}

/// <summary>A personal tool (<c>tools.json</c>); tiers are ordered weakest to strongest and the first is the free starter tier.</summary>
public sealed class ToolDef : ContentObject
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<ToolTierDef> Tiers { get; set; } = [];
}

/// <summary>A gatherable world node (<c>resource_nodes.json</c>): trees never regrow by themselves, rock nodes regenerate on a timer.</summary>
public sealed class ResourceNodeDef : ContentObject
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Tool { get; set; } = "";
    public string MinTier { get; set; } = "";
    public int Hp { get; set; }
    public List<YieldDef> Yields { get; set; } = [];
    /// <summary>Respawn delay range in in-game days after depletion; both 0 = the node is removed and never regenerates.</summary>
    public int RegenDaysMin { get; set; }
    public int RegenDaysMax { get; set; }
    /// <summary>Item that plants this node again (trees: <c>sapling</c>); null = cannot be planted.</summary>
    public string? ReplantItem { get; set; }
    /// <summary>Days a freshly planted node needs before it can be harvested.</summary>
    public int GrowDays { get; set; }
}
