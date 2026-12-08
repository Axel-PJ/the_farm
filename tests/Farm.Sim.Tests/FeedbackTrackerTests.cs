using Farm.Protocol;
using Farm.Protocol.Client;

namespace Farm.Sim.Tests;

/// <summary>M3a 2g: feedback cues released on acknowledgement (Godot-free).</summary>
public sealed class FeedbackTrackerTests
{
    private static readonly (int X, int Y) Origin = (0, 0);
    private static readonly IReadOnlyList<ResourceNodeSnapshot> NoNodes = [];

    private static CommandAck Ack(uint seq, CommandStatus status = CommandStatus.Ok) =>
        new() { ClientSeq = seq, Status = status };

    private static ResourceNodeSnapshot Node(ulong id, string def, int x, int y) =>
        new() { Id = id, Def = def, X = x, Y = y };

    [Fact]
    public void Area_till_ack_ok_yields_paired_tiles()
    {
        var tracker = new FeedbackTracker();
        tracker.Sent(7, new AreaTillIntent { Xs = [1, 2], Ys = [5, 5] }, NoNodes, Origin);

        var cue = tracker.OnAck(Ack(7));

        Assert.NotNull(cue);
        Assert.Equal(ParticleKind.Soil, cue.Particles);
        Assert.Equal(SoundId.Till, cue.Sound);
        Assert.Equal(new[] { (1, 5), (2, 5) }, cue.Tiles);
        Assert.Null(cue.ShakeNodeId);
    }

    [Fact]
    public void Gathering_a_tree_plays_chop_with_wood_and_shakes_the_node()
    {
        var tracker = new FeedbackTracker();
        var nodes = new[] { Node(42, "tree", 3, 4) };
        tracker.Sent(1, new GatherNodeIntent { NodeId = 42 }, nodes, Origin);

        var cue = tracker.OnAck(Ack(1));

        Assert.NotNull(cue);
        Assert.Equal(ParticleKind.Wood, cue.Particles);
        Assert.Equal(SoundId.Chop, cue.Sound);
        Assert.Equal(new[] { (3, 4) }, cue.Tiles);
        Assert.Equal(42UL, cue.ShakeNodeId);
    }

    [Fact]
    public void Gathering_a_rock_plays_mine_with_stone_and_shakes_the_node()
    {
        var tracker = new FeedbackTracker();
        var nodes = new[] { Node(9, "rock", 6, 2) };
        tracker.Sent(2, new GatherNodeIntent { NodeId = 9 }, nodes, Origin);

        var cue = tracker.OnAck(Ack(2));

        Assert.NotNull(cue);
        Assert.Equal(ParticleKind.Stone, cue.Particles);
        Assert.Equal(SoundId.Mine, cue.Sound);
        Assert.Equal(new[] { (6, 2) }, cue.Tiles);
        Assert.Equal(9UL, cue.ShakeNodeId);
    }

    [Fact]
    public void Upgrading_a_tool_sparks_at_the_player_tile()
    {
        var tracker = new FeedbackTracker();
        tracker.Sent(3, new UpgradeToolIntent { Tool = "hoe" }, NoNodes, (8, -1));

        var cue = tracker.OnAck(Ack(3));

        Assert.NotNull(cue);
        Assert.Equal(ParticleKind.Spark, cue.Particles);
        Assert.Equal(SoundId.Forge, cue.Sound);
        Assert.Equal(new[] { (8, -1) }, cue.Tiles);
        Assert.Null(cue.ShakeNodeId);
    }

    [Fact]
    public void Refused_ack_returns_null()
    {
        var tracker = new FeedbackTracker();
        tracker.Sent(4, new TillIntent { X = 1, Y = 1 }, NoNodes, Origin);

        Assert.Null(tracker.OnAck(Ack(4, CommandStatus.Rejected)));
    }

    [Fact]
    public void Second_ack_for_the_same_seq_returns_null()
    {
        var tracker = new FeedbackTracker();
        tracker.Sent(5, new WaterIntent { X = 2, Y = 2 }, NoNodes, Origin);

        Assert.NotNull(tracker.OnAck(Ack(5)));
        Assert.Null(tracker.OnAck(Ack(5)));
    }

    [Fact]
    public void Refused_ack_still_forgets_the_cue()
    {
        var tracker = new FeedbackTracker();
        tracker.Sent(6, new TillIntent { X = 1, Y = 1 }, NoNodes, Origin);

        Assert.Null(tracker.OnAck(Ack(6, CommandStatus.Invalid)));
        Assert.Null(tracker.OnAck(Ack(6)));
    }

    [Fact]
    public void Intent_without_feedback_produces_no_cue()
    {
        var tracker = new FeedbackTracker();
        tracker.Sent(8, new SleepIntent { Sleeping = true }, NoNodes, Origin);

        Assert.Null(tracker.OnAck(Ack(8)));
    }

    [Fact]
    public void Gathering_an_unknown_node_produces_no_cue()
    {
        var tracker = new FeedbackTracker();
        tracker.Sent(9, new GatherNodeIntent { NodeId = 999 }, [Node(1, "tree", 0, 0)], Origin);

        Assert.Null(tracker.OnAck(Ack(9)));
    }

    [Fact]
    public void Unknown_seq_returns_null()
    {
        var tracker = new FeedbackTracker();

        Assert.Null(tracker.OnAck(Ack(100)));
    }

    [Fact]
    public void Area_lists_of_different_lengths_use_the_shorter_one()
    {
        var tracker = new FeedbackTracker();
        tracker.Sent(10, new AreaWaterIntent { Xs = [0, 1, 2], Ys = [7, 7] }, NoNodes, Origin);

        var cue = tracker.OnAck(Ack(10));

        Assert.NotNull(cue);
        Assert.Equal(new[] { (0, 7), (1, 7) }, cue.Tiles);
    }
}
