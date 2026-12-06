using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TFDeck.Setup;

/// <summary>
/// TF Deck 설치 프로그램. 뒤에 묶음이 붙어 있으면(TFDeckSetup.exe) 설치하고,
/// 없으면(설치 폴더의 Uninstall.exe, Windows 설정 → 앱에서 제거를 누르면 뜬다) 제거한다.
/// </summary>
internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (Payload.Find() is { } payload) Application.Run(new SetupForm(payload));
        else Uninstall();
    }

    private static void Uninstall()
    {
        const string title = "TF Deck 제거";
        if (!Installer.Installed)
        {
            MessageBox.Show("TF Deck이 설치돼 있지 않아요.", title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var answer = MessageBox.Show(
            "TF Deck을 지울까요?\n\n덱의 키가 더 이상 동작하지 않아요. 키 배치와 페어링은 남겨 두어서, 다시 설치하면 그대로 쓸 수 있어요.",
            title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return;
        try
        {
            Installer.Uninstall();
            MessageBox.Show("TF Deck을 지웠어요.", title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception e)
        {
            MessageBox.Show("다 지우지 못했어요.\n\n" + e.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}

/// <summary>설치 창. 설치를 누르면 설치하고 TF Deck 을 연다.</summary>
internal sealed class SetupForm : Form
{
    private readonly Payload payload;
    private readonly Label status;
    private readonly ProgressBar progress;
    private readonly Button install;
    private readonly Button cancel;
    private bool busy;

    public SetupForm(Payload payload)
    {
        this.payload = payload;
        var update = Installer.Installed;
        Text = "TF Deck 설치";
        Font = SystemFonts.MessageBoxFont;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(LogicalToDeviceUnits(12));
        var width = LogicalToDeviceUnits(440);

        var heading = new Label
        {
            Text = update ? "TF Deck을 새 버전으로 바꿔요" : "TF Deck을 설치해요",
            Font = new Font(Font.FontFamily, Font.SizeInPoints * 1.4f, FontStyle.Bold, GraphicsUnit.Point),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(8)),
        };
        var body = new Label
        {
            Text = update
                ? "열려 있는 TF Deck은 닫았다가 다시 열어요.\n키 배치와 페어링은 그대로예요."
                : "덱 설정 앱과, 로그인하면 덱의 키를 받는 백그라운드 프로그램을\n이 사용자에게 설치해요. 관리자 권한은 필요 없어요.\n설치가 끝나면 TF Deck이 열려요.",
            AutoSize = true,
            MaximumSize = new Size(width, 0),
            Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(12)),
        };
        status = new Label { AutoSize = true, Visible = false, Text = "설치하는 중…" };
        progress = new ProgressBar { Style = ProgressBarStyle.Marquee, Width = width, Visible = false };
        install = new Button { Text = "설치", AutoSize = true, MinimumSize = new Size(LogicalToDeviceUnits(88), 0) };
        cancel = new Button { Text = "취소", AutoSize = true, MinimumSize = new Size(LogicalToDeviceUnits(88), 0), DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, LogicalToDeviceUnits(12), 0, 0),
        };
        buttons.Controls.AddRange([cancel, install]);

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        layout.Controls.AddRange([heading, body, status, progress, buttons]);
        Controls.Add(layout);
        AcceptButton = install;
        CancelButton = cancel;
        install.Click += async (_, _) => await InstallAsync();
        FormClosing += (_, e) => e.Cancel = busy;
    }

    private async Task InstallAsync()
    {
        busy = true;
        install.Enabled = cancel.Enabled = false;
        status.Visible = progress.Visible = true;
        try
        {
            await Task.Run(() => Installer.Install(payload));
        }
        catch (Exception e)
        {
            busy = false;
            install.Enabled = cancel.Enabled = true;
            status.Visible = progress.Visible = false;
            MessageBox.Show(this, "설치하지 못했어요.\n\n" + e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        Installer.Start(Installer.App);
        busy = false;
        Close();
    }
}
