using Farm.Protocol.Client;

namespace Farm.Client;

/// <summary>The permanent "next Merchant visit" HUD line. Presentation only: derived each frame from replicated state.</summary>
public partial class Hud
{
    public string MerchantText { get; private set; } = "";

    private void UpdateMerchantIndicator() =>
        MerchantText = MerchantIndicator.Text(_s.Client.ClockDay, _s.Client.ClockTickOfDay, _s.Client.Tech, _s.Db.Merchant);
}
