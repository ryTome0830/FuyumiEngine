#if ANDROID
using System;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using Microsoft.Xna.Framework;

namespace FuyumiEngine;

[Activity(
    Label = "@string/app_name",
    MainLauncher = true,
    AlwaysRetainTaskState = true,
    LaunchMode = LaunchMode.SingleInstance,
    ScreenOrientation = ScreenOrientation.Landscape,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.ScreenSize)]
public sealed class AndroidActivity : AndroidGameActivity
{
    FuyumiSimulator _game = null!;

    protected override void OnCreate(Bundle bundle)
    {
        base.OnCreate(bundle);

        FuyumiSimulator.UiScale = Resources.DisplayMetrics.Density;
        _game = new FuyumiSimulator
        {
            RequestMobileTextInput = ShowTextInput
        };

        View gameView = _game.Services.GetService(typeof(View)) as View
            ?? throw new InvalidOperationException("MonoGame did not provide an Android game view.");
        SetContentView(gameView);
        _game.Run();
    }

    void ShowTextInput(string initialText, bool numeric, Action<string> onConfirm, Action onCancel)
    {
        RunOnUiThread(() =>
        {
            EditText input = new(this)
            {
                Text = initialText,
                InputType = numeric
                    ? InputTypes.ClassNumber | InputTypes.NumberFlagDecimal | InputTypes.NumberFlagSigned
                    : InputTypes.ClassText
            };
            input.SetSelection(input.Text?.Length ?? 0);

            AlertDialog dialog = new AlertDialog.Builder(this)
                .SetTitle(numeric ? "数値を入力" : "プリセット名")
                .SetView(input)
                .SetPositiveButton("確定", (_, _) => onConfirm(input.Text ?? string.Empty))
                .SetNegativeButton("キャンセル", (_, _) => onCancel())
                .Create();
            dialog.SetOnCancelListener(new CancelListener(onCancel));
            dialog.Window?.SetSoftInputMode(SoftInput.StateAlwaysVisible | SoftInput.AdjustResize);
            dialog.Show();
            dialog.Window?.SetSoftInputMode(SoftInput.StateAlwaysVisible | SoftInput.AdjustResize);

            input.PostDelayed(() =>
            {
                InputMethodManager keyboard = GetSystemService(InputMethodService) as InputMethodManager;
                keyboard?.ShowSoftInput(input, ShowFlags.Implicit);
            }, 200);
        });
    }

    sealed class CancelListener(Action onCancel) : Java.Lang.Object, IDialogInterfaceOnCancelListener
    {
        public void OnCancel(IDialogInterface dialog) => onCancel();
    }
}
#endif
