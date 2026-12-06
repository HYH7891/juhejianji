using System;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using System.Windows.Controls;

static class Program {
    [STAThread]
    static void Main() {
        Application.EnableVisualStyles();
        var f = new Form { Text = "probe", Width = 800, Height = 600 };
        var host = new ElementHost { Dock = DockStyle.Fill };
        var media = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual };
        host.Child = media;
        f.Controls.Add(host);
        Application.Run(f);
    }
}
