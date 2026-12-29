using System.Runtime.InteropServices;
using Sparehost.Engine;

namespace Sparehost.App;

/// <summary>Small helpers every screen uses.</summary>
public static class Ui
{
    /// <summary>Runs this on the main loop. The engine raises its events on any thread; widgets may only be touched there.</summary>
    public static void Post(Action action) => GLib.Functions.IdleAdd(0, () => { action(); return false; });

    public static Gtk.Button IconButton(string icon, string tooltip, string? action = null, bool flat = false)
    {
        var button = Gtk.Button.NewFromIconName(icon);
        button.TooltipText = tooltip;
        if (action is not null) button.ActionName = action;
        if (flat) button.AddCssClass("flat");
        Name(button, tooltip);
        return button;
    }

    public static Gtk.Button TextButton(string label, Action clicked, params string[] styles)
    {
        var button = Gtk.Button.NewWithMnemonic(label);
        foreach (var style in styles) button.AddCssClass(style);
        button.OnClicked += (_, _) => clicked();
        return button;
    }

    /// <summary>Copies a text; its picture says for a moment that it did.</summary>
    public static Gtk.Button CopyButton(string text)
    {
        var button = IconButton("edit-copy-symbolic", "Copy", flat: true);
        button.Valign = Gtk.Align.Center;
        button.OnClicked += (_, _) =>
        {
            button.GetClipboard().SetText(text);
            button.IconName = "object-select-symbolic";
            GLib.Functions.TimeoutAdd(0, 1500, () => { button.IconName = "edit-copy-symbolic"; return false; });
        };
        return button;
    }

    public static Gtk.Label Label(string text, params string[] styles)
    {
        var label = Gtk.Label.New(text);
        foreach (var style in styles) label.AddCssClass(style);
        return label;
    }

    public static Gtk.Image Icon(string name, int size = 16, params string[] styles)
    {
        var image = Gtk.Image.NewFromIconName(name);
        image.PixelSize = size;
        image.AccessibleRole = Gtk.AccessibleRole.Presentation;
        foreach (var style in styles) image.AddCssClass(style);
        return image;
    }

    public static Gio.MenuItem Item(string label, string action, string? target = null)
    {
        var item = Gio.MenuItem.New(label, null);
        item.SetActionAndTargetValue(action, target is null ? null : GLib.Variant.NewString(target));
        return item;
    }

    public static string? Text(GLib.Variant? value)
    {
        return value?.GetString(out _);
    }

    /// <summary>A question with Cancel first. The answer is the response's id, "cancel" for Escape.</summary>
    public static Task<string> AskAsync(Gtk.Widget parent, Adw.AlertDialog dialog)
    {
        var answer = new TaskCompletionSource<string>();
        dialog.OnResponse += (_, args) => answer.TrySetResult(args.Response);
        dialog.Present(parent);
        return answer.Task;
    }

    public static Adw.AlertDialog Question(string heading, string body, string act, Adw.ResponseAppearance look = Adw.ResponseAppearance.Default, bool byReturn = true)
    {
        var dialog = Adw.AlertDialog.New(heading, body);
        dialog.AddResponse("cancel", "_Cancel");
        dialog.AddResponse("act", act);
        dialog.SetResponseAppearance("act", look);
        dialog.CloseResponse = "cancel";
        // Return never triggers something that is hard to take back.
        if (byReturn && look != Adw.ResponseAppearance.Destructive) dialog.DefaultResponse = "act";
        return dialog;
    }

    /// <summary>What a screen reader says for a control without a text of its own.</summary>
    public static void Name(Gtk.Widget widget, string name) => SetText(widget, Gtk.AccessibleProperty.Label, name);

    /// <summary>What a screen reader adds after a control's name.</summary>
    public static void Describe(Gtk.Widget widget, string text) => SetText(widget, Gtk.AccessibleProperty.Description, text);

    // Gir.Core has no binding for these two (they take C arrays of values), so they are called directly.
    static unsafe void SetText(Gtk.Widget widget, Gtk.AccessibleProperty property, string text)
    {
        var kind = (int)property;
        var value = stackalloc GValue[1];
        value[0] = default;
        gtk_accessible_property_init_value(kind, value);
        g_value_set_string(value, text);
        gtk_accessible_update_property_value(widget.Handle.DangerousGetHandle(), 1, &kind, value);
        g_value_unset(value);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct GValue { public nint Type; public long A, B; }

    [DllImport("libgtk-4.so.1")] static extern unsafe void gtk_accessible_property_init_value(int property, GValue* value);
    [DllImport("libgtk-4.so.1")] static extern unsafe void gtk_accessible_update_property_value(nint self, int count, int* properties, GValue* values);
    [DllImport("libgobject-2.0.so.0")] static extern unsafe void g_value_set_string(GValue* value, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport("libgobject-2.0.so.0")] static extern unsafe void g_value_unset(GValue* value);

    /// <summary>The words of an error for a person: ours are written for one, others get a plain sentence in front.</summary>
    public static string Say(Exception error) => error is Failure ? error.Message : $"Something went wrong: {error.Message}";
}
