using System.Globalization;
using Dynotch.Core.Localization;
using Dynotch.Core.Transfer;

namespace Dynotch.App.Transfer;

internal enum PhoneLink { NoSession, Waiting, Connected, Left }

/// <summary>Which phone is connected to the transfer session, in words (settings page and transfer window).</summary>
internal static class PhoneStatus
{
    public static (PhoneLink Link, string Text) Describe(TransferSession? session)
    {
        if (session is not { IsActive: true })
        {
            return (PhoneLink.NoSession, Loc.Get("Transfer_StatusNone"));
        }

        static string Time(DateTimeOffset t) => t.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
        var device = session.Device;
        if (device is null)
        {
            return (PhoneLink.Waiting, Loc.Format("Transfer_StatusWaiting", Time(session.ExpiresAt)));
        }

        return session.IsDeviceConnected
            ? (PhoneLink.Connected, Loc.Format("Transfer_StatusConnected", device.Name, device.Address, Time(device.FirstSeen)))
            : (PhoneLink.Left, Loc.Format("Transfer_StatusLeft", device.Name, Time(device.LastSeen), Time(session.ExpiresAt)));
    }
}
