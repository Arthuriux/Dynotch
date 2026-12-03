using Dynotch.Core.Abstractions;
using Dynotch.Core.ControlCenter;
using Dynotch.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Dynotch.App.Settings.Pages;

/// <summary>Audio output and control center (spec §18, §19, §30).</summary>
public sealed class AudioPage : SettingsPageBase
{
    public AudioPage() : base("Section_Audio")
    {
        var control = App.Services.GetRequiredService<ControlCenterModule>();
        var c = Current.ControlCenter;

        Header("Control_Output");
        var devices = control.Audio.GetDevices(AudioFlow.Output);
        if (devices.Count == 0)
        {
            Paragraph(Dynotch.Core.Localization.Loc.Get("Control_NoOutput"));
        }
        else
        {
            var current = devices.FirstOrDefault(d => d.IsDefault)?.Id ?? devices[0].Id;
            var combo = Combo(devices.Select(d => (d.Id, d.Name)), current, id => control.SelectOutput(id));
            combo.MinWidth = 260;
            Card("Control_DefaultOutput", combo, "Control_DefaultOutput_Desc");
        }

        Card("Control_ShowVolume", Toggle(c.ShowVolumeInIsland, on => UpdateControl(x => x with { ShowVolumeInIsland = on })), "Control_ShowVolume_Desc");
        Add(ActionButton("Control_SoundSettings", () => control.Execute(SystemAction.OpenSoundSettings)));

        Header("Control_SystemActions");
        Card("Control_ConfirmDangerous", Toggle(c.ConfirmDangerousActions, on => UpdateControl(x => x with { ConfirmDangerousActions = on })), "Control_ConfirmDangerous_Desc");
    }

    private void UpdateControl(Func<ControlCenterSettings, ControlCenterSettings> change) =>
        Update(s => s with { ControlCenter = change(s.ControlCenter) });
}
