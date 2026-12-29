using System.Text.RegularExpressions;
using Godot;
using Noobietoria.Network;
using Noobietoria.UI.Material;

namespace Noobietoria.UI;

public partial class AuthScreen : ScreenBase
{
    private Button _loginTab = null!, _registerTab = null!, _submit = null!;
    private LineEdit _email = null!, _username = null!, _password = null!, _confirm = null!;
    private bool _register;

    public override async void _Ready()
    {
        var group = new ButtonGroup();
        Button Tab(string text, bool register)
        {
            var tab = Md.Button(text, () => SetMode(register), Md.Kind.Chip);
            tab.ToggleMode = true;
            tab.ButtonGroup = group;
            tab.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            return tab;
        }
        _loginTab = Tab("Đăng nhập", false);
        _registerTab = Tab("Đăng ký", true);
        _loginTab.ButtonPressed = true;
        _email = Md.TextField("Email", maxLength: 254);
        _username = Md.TextField("Tên người chơi", maxLength: 20);
        _password = Md.TextField("Mật khẩu", secret: true, maxLength: 128);
        _confirm = Md.TextField("Nhập lại mật khẩu", secret: true, maxLength: 128);
        _submit = Md.Button("Đăng nhập", Submit);
        _submit.CustomMinimumSize = new Vector2(0, 48);
        _password.TextSubmitted += _ => { if (!_register) Submit(); };
        _confirm.TextSubmitted += _ => Submit();

        var form = Md.Column(14, Md.Mascot("wave", 92), Md.Image("res://img/logofullwhite.svg", 0, 56),
            Md.Row(8, _loginTab, _registerTab), _email, _username, _password, _confirm, _submit);
        form.CustomMinimumSize = new Vector2(360, 0);
        var center = new CenterContainer();
        AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        center.AddChild(Md.Panel(Md.Padding(form, 12)));
        SetMode(false);

        // Tiến trình chỉ chuyển deeplink thì không được đụng vào phiên.
        if (DeeplinkRouter.Instance.IsForwarding) return;
        var restored = false;
        await RunAsync(async () =>
        {
            var auth = SessionManager.Instance.Auth;
            restored = auth.IsLoggedIn || await auth.RestoreAsync();
        });
        if (!IsInsideTree()) return;
        SceneRouter.Instance.HandleAuthLink();
        if (restored) SceneRouter.Instance.GoToLobby();
    }

    private void SetMode(bool register)
    {
        _register = register;
        _username.Visible = _confirm.Visible = register;
        _email.PlaceholderText = register ? "Email" : "Email hoặc tên người chơi";
        _submit.Text = register ? "Đăng ký" : "Đăng nhập";
        _confirm.Text = "";
    }

    private async void Submit()
    {
        if (Busy) return;
        var email = _email.Text.Trim();
        var username = _username.Text.Trim();
        var password = _password.Text;
        if (Validate(email, username, password) is { } error)
        {
            Notify(error, error: true);
            return;
        }

        _submit.Disabled = true;
        await RunAsync(async () =>
        {
            var auth = SessionManager.Instance.Auth;
            if (_register) await auth.RegisterAsync(email, username, password);
            else await auth.LoginAsync(email, password);
            SceneRouter.Instance.GoToLobby();
        });
        if (IsInsideTree()) _submit.Disabled = false;
    }

    private string? Validate(string email, string username, string password)
    {
        if (_register)
        {
            if (!Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$")) return "Email không hợp lệ.";
            if (!Regex.IsMatch(username, @"\A[A-Za-z0-9_]{3,20}\z"))
                return "Tên người chơi dài 3-20 ký tự, chỉ gồm chữ không dấu, số và _.";
        }
        else
        {
            // Đăng nhập được bằng email hoặc tên người chơi.
            if (email == "") return "Hãy nhập email hoặc tên người chơi.";
            if (email.Contains('@'))
            {
                if (!Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$")) return "Email không hợp lệ.";
            }
            else if (!Regex.IsMatch(email, @"\A[A-Za-z0-9_]{3,20}\z"))
            {
                return "Tên người chơi dài 3-20 ký tự, chỉ gồm chữ không dấu, số và _.";
            }
        }
        if (_register && password.Length < 12) return "Mật khẩu phải có ít nhất 12 ký tự.";
        if (_register && password != _confirm.Text) return "Mật khẩu nhập lại không khớp.";
        return null;
    }
}
