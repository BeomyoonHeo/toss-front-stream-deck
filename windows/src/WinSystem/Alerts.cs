using Microsoft.Win32;
using Windows.UI.Notifications;

namespace TFDeck.WinSystem;

/// <summary>
/// Windows 알림. 패키지로 설치한 앱이 아니어서 AUMID 를 HKCU 에 적어 두고 그 이름(TF Deck)으로 보낸다.
/// </summary>
public static class Alerts
{
    public const string AppId = "dev.tfdeck.win";
    private const string Dropped = "deck-dropped";

    /// <summary>보냈으면 null, 보내지 못했으면 그 까닭</summary>
    public static Task<string?> DeckDroppedAsync(string deckName)
    {
        try
        {
            Register();
            var notifier = ToastNotificationManager.CreateToastNotifier(AppId);
            if (Setting(notifier) is { } setting && setting != NotificationSetting.Enabled)
            {
                return Task.FromResult<string?>("Windows 알림 설정에서 TF Deck 알림이 꺼져 있음");
            }
            var content = ToastNotificationManager.GetTemplateContent(ToastTemplateType.ToastText02);
            var texts = content.GetElementsByTagName("text");
            texts[0].AppendChild(content.CreateTextNode("덱 연결이 끊겼어요"));
            texts[1].AppendChild(content.CreateTextNode($"1분 넘게 {deckName}에 다시 연결하지 못했어요. 덱이 켜져 있고 이 PC와 같은 Wi-Fi에 있는지 확인해 주세요."));
            notifier.Show(new ToastNotification(content) { Tag = Dropped, Group = Dropped });
            return Task.FromResult<string?>(null);
        }
        catch (Exception e)
        {
            return Task.FromResult<string?>(e.Message);
        }
    }

    /// <summary>다시 연결되면 남아 있는 끊김 알림을 거둔다.</summary>
    public static void ClearDropped()
    {
        try
        {
            ToastNotificationManager.History.Remove(Dropped, Dropped, AppId);
        }
        catch (Exception)
        {
            // 보낸 적이 없거나 알림을 쓸 수 없다
        }
    }

    /// <summary>알림 센터가 이 AUMID 의 이름을 찾는 곳</summary>
    private static void Register()
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Classes\AppUserModelId\" + AppId);
        key.SetValue("DisplayName", "TF Deck");
    }

    /// <summary>알림 허용 여부. 읽지 못하면 null 이고, 그때는 보내 본다.</summary>
    private static NotificationSetting? Setting(ToastNotifier notifier)
    {
        try
        {
            return notifier.Setting;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
