using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Styling;
using IranVPN.Core.Domain;
using System.Runtime.InteropServices;
namespace IranVPN.App;
public sealed partial class MainWindow
{
    private string? lastMotionTab;
    private Button? lastMotionConnectButton;
    private string? lastMotionConnectBackground, lastMotionConnectBorder;
    private bool? lastMotionConnectEnabled;
    [DllImport("user32.dll", EntryPoint="SystemParametersInfoW", SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowsAnimation(uint action,uint parameter,[MarshalAs(UnmanagedType.Bool)]out bool enabled,uint flags);
    private static bool OsMotionAllowed()
    {
        if (!OperatingSystem.IsWindows()) return true; // explicit in-app preference on other desktops
        try { return !GetWindowsAnimation(0x1042,0,out bool enabled,0) || enabled; }
        catch { return true; }
    }
    private bool MotionEnabled => UiMotionPolicy.Enabled(_vault.Data.Preferences.ReduceMotion,IsMatte,OsMotionAllowed());
    private async Task FadeOnceAsync(Control target)
    {
        if(!MotionEnabled)return;
        try
        {
            var animation=new Animation
            {
                Duration=TimeSpan.FromMilliseconds(UiMotionPolicy.NavigationMs),
                Easing=new CubicEaseOut(),
                Children={
                    new KeyFrame{Cue=new Cue(0d),Setters={new Setter(Visual.OpacityProperty,0.88d)}},
                    new KeyFrame{Cue=new Cue(1d),Setters={new Setter(Visual.OpacityProperty,1d)}}
                }
            };
            await animation.RunAsync(target);
        }
        catch { target.Opacity=1; } // Decorative motion must never prevent navigation.
    }
    private void ApplyConnectMotion(Button target,string background,string border)
    {
        bool enabled=MotionEnabled;
        bool sameButton=ReferenceEquals(lastMotionConnectButton,target);
        if(!sameButton||lastMotionConnectEnabled!=enabled)
        {
            target.Transitions=enabled?new Transitions{
                new BrushTransition{Property=TemplatedControl.BackgroundProperty,Duration=TimeSpan.FromMilliseconds(UiMotionPolicy.StateMs),Easing=new CubicEaseOut()},
                new BrushTransition{Property=TemplatedControl.BorderBrushProperty,Duration=TimeSpan.FromMilliseconds(UiMotionPolicy.StateMs),Easing=new CubicEaseOut()}
            }:null;
        }
        if(!sameButton||lastMotionConnectBackground!=background||lastMotionConnectEnabled!=enabled) target.Background=BrushOf(background);
        if(!sameButton||lastMotionConnectBorder!=border||lastMotionConnectEnabled!=enabled) target.BorderBrush=BrushOf(border);
        lastMotionConnectButton=target;lastMotionConnectBackground=background;lastMotionConnectBorder=border;lastMotionConnectEnabled=enabled;
    }
}
