using FalloutRemake.Runtime;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    /// <summary>KLA-001: ktsmoke's spatial (Downtown's woodsmoke room) on the hex just entered; its display_msg goes to the
    /// HUD log, once.</summary>
    private void StepOnTrigger()
    {
        if (_campaign == null || InCombat || !_campaign.EnterTriggerHex()) return;
        foreach (string line in _campaign.TakeTriggerLines())
        {
            NavigationStatus(line);
            _hud.Modular.AppendLog("exploration", line, repeat: true);
        }
    }
}
