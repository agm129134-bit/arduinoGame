// 單一 exe 發行版啟動器：把 ReleaseBuilder 產出的遊戲 zip 內嵌成資源。
// 第一次執行時解壓到 %LOCALAPPDATA%\RollingLeap3D\<版本>，之後直接啟動 ThiefGameUnity.exe。
// 由 build.ps1 編譯 (.NET Framework 4 內建 csc，不需另外安裝)。
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

static class Launcher
{
    const string GameExe = "ThiefGameUnity.exe";

    [STAThread]
    static int Main(string[] args)
    {
        string version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RollingLeap3D");
        string installDir = Path.Combine(root, "v" + version);
        string marker = Path.Combine(installDir, ".installed");

        try
        {
            if (!File.Exists(marker)) ExtractWithProgress(root, installDir, marker);

            string exe = Directory.GetFiles(installDir, GameExe, SearchOption.AllDirectories).FirstOrDefault();
            if (exe == null) throw new FileNotFoundException("找不到 " + GameExe);

            var psi = new ProcessStartInfo(exe)
            {
                WorkingDirectory = Path.GetDirectoryName(exe),
                Arguments = string.Join(" ", args.Select(a => "\"" + a + "\"")),
                UseShellExecute = false
            };
            Process.Start(psi);
            return 0;
        }
        catch (Exception e)
        {
            MessageBox.Show("無法啟動遊戲：\n" + e.Message, "極速躍動 3D", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    static void ExtractWithProgress(string root, string installDir, string marker)
    {
        Application.EnableVisualStyles();
        var form = new Form
        {
            Text = "極速躍動 3D",
            Width = 380, Height = 120,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterScreen,
            MaximizeBox = false, MinimizeBox = false, ControlBox = false
        };
        form.Controls.Add(new Label
        {
            Text = "第一次啟動，正在準備遊戲檔案…",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Microsoft JhengHei", 11f)
        });

        Exception error = null;
        form.Shown += (s, e) => new Thread(() =>
        {
            try { Extract(root, installDir, marker); }
            catch (Exception ex) { error = ex; }
            form.BeginInvoke((Action)form.Close);
        }) { IsBackground = true }.Start();
        Application.Run(form);
        if (error != null) throw error;
    }

    static void Extract(string root, string installDir, string marker)
    {
        Directory.CreateDirectory(root);
        // 先解到暫存資料夾再改名，避免中途關掉留下半套檔案
        string temp = installDir + ".tmp";
        if (Directory.Exists(temp)) Directory.Delete(temp, true);
        if (Directory.Exists(installDir)) Directory.Delete(installDir, true);

        string res = Assembly.GetExecutingAssembly().GetManifestResourceNames().First(n => n.EndsWith("game.zip"));
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(res))
        using (var zip = new ZipArchive(s, ZipArchiveMode.Read))
        {
            zip.ExtractToDirectory(temp);
        }
        Directory.Move(temp, installDir);
        File.WriteAllText(marker, DateTime.Now.ToString("o"));
    }
}
