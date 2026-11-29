// SoundComfort - notification area icon with quick on/off and profile switching.
// Copyright (c) icscodesings. All rights reserved.
using System;
using System.Drawing;
using System.Windows.Forms;
using SoundComfort.Core;

namespace SoundComfort.App;

internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ControlModel _model;
    private readonly ToolStripMenuItem _enabled;
    private readonly ToolStripMenuItem _profiles;

    public TrayIcon(ControlModel model, Action open, Action exit)
    {
        _model = model;
        _enabled = new ToolStripMenuItem("Procesado activado") { CheckOnClick = false };
        _enabled.Click += (_, _) => _model.ToggleEnabled();
        _profiles = new ToolStripMenuItem("Perfil");
        foreach (var p in Profiles.All)
        {
            var item = new ToolStripMenuItem(p.Name) { Tag = p.Id };
            item.Click += (_, _) => _model.SelectProfile(p.Id);
            _profiles.DropDownItems.Add(item);
        }
        var menu = new ContextMenuStrip { ShowImageMargin = false };
        menu.Items.Add(new ToolStripMenuItem("Abrir SoundComfort", null, (_, _) => open()) { Font = new Font(menu.Font, FontStyle.Bold) });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_enabled);
        menu.Items.Add(_profiles);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Salir", null, (_, _) => exit()));
        menu.Opening += (_, _) => Sync();

        _icon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Visible = true,
            ContextMenuStrip = menu,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) open(); };
        Sync();
        _model.SettingsChanged += Sync;
    }

    private static Icon LoadIcon()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (path is not null && Icon.ExtractAssociatedIcon(path) is Icon i) return i;
        }
        catch (Exception) { }
        return SystemIcons.Application;
    }

    public void Sync()
    {
        var s = _model.Settings;
        _enabled.Checked = s.Enabled;
        foreach (ToolStripMenuItem item in _profiles.DropDownItems)
            item.Checked = item.Tag is ProfileId id && id == s.Profile;
        var name = Profiles.All[(int)s.Profile].Name;
        var text = s.Enabled ? $"SoundComfort · {name} · nivel {Scales.LufsToComfort(s.TargetLufs):0.#}" : "SoundComfort · desactivado";
        _icon.Text = text.Length > 63 ? text[..63] : text;
    }

    public void Notify(string title, string text) => _icon.ShowBalloonTip(2500, title, text, ToolTipIcon.None);

    public void Dispose()
    {
        _model.SettingsChanged -= Sync;
        _icon.Visible = false;
        _icon.Dispose();
    }
}
