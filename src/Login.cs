using System;
using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

internal static class Login
{
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool LogonUser(string user, string domain, IntPtr password, int type, int provider, out IntPtr token);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr token);

    private static int Validate(SecureString password)
    {
        IntPtr ptr = Marshal.SecureStringToGlobalAllocUnicode(password);
        try
        {
            IntPtr token;
            if (!LogonUser(Environment.UserName, Environment.UserDomainName, ptr, 2, 0, out token))
                return Marshal.GetLastWin32Error();
            CloseHandle(token);
            return 0;
        }
        finally { Marshal.ZeroFreeGlobalAllocUnicode(ptr); }
    }

    public static SecureString Ask(Window owner = null)
    {
        var window = (Window)XamlReader.Parse(@"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
    Title='Agent Desktop' WindowStartupLocation='CenterScreen'
    Width='430' SizeToContent='Height' ResizeMode='NoResize'
    Background='#F6F8FB' Foreground='#18283D'>
    <StackPanel Margin='28,24,28,26'>
        <DockPanel>
            <Border Width='40' Height='40' CornerRadius='10' Background='#1957BF' DockPanel.Dock='Left' Margin='0,0,14,0'>
                <Path Stroke='White' StrokeThickness='1.6' HorizontalAlignment='Center' VerticalAlignment='Center'
                      Data='M 1,2 H 23 V 17 H 1 Z M 12,17 V 22 M 6,22 H 18' />
            </Border>
            <StackPanel>
                <TextBlock Name='Heading' FontSize='19' FontWeight='SemiBold'/>
                <TextBlock Name='Account' Foreground='#50647D' Margin='0,2,0,0'/>
            </StackPanel>
        </DockPanel>
        <TextBlock Name='Label' FontSize='13' Margin='0,24,0,7'/>
        <PasswordBox Name='Secret' MaxLength='1024' Padding='8,7' BorderBrush='#ACBED8' FontSize='15'/>
        <TextBlock Name='Error' TextWrapping='Wrap' FontSize='13' Foreground='#C42B31' Margin='0,6,0,0'/>
        <TextBlock Name='Note' TextWrapping='Wrap' FontSize='12' Foreground='#50647D' Margin='0,4,0,20'/>
        <StackPanel Orientation='Horizontal' HorizontalAlignment='Right'>
            <Button Name='Cancel' IsCancel='True' Width='80' Height='34' Background='White' BorderBrush='#CFD9E4'/>
            <Button Name='Connect' IsDefault='True' Width='100' Height='34' Margin='10,0,0,0'
                Background='#1957BF' Foreground='White' BorderThickness='0'/>
        </StackPanel>
    </StackPanel>
</Window>");
        if (owner != null && owner.IsVisible) { window.Owner = owner; window.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        window.Language = System.Windows.Markup.XmlLanguage.GetLanguage(System.Globalization.CultureInfo.CurrentUICulture.IetfLanguageTag);
        window.FontFamily = new System.Windows.Media.FontFamily(Language.Font);
        ((TextBlock)window.FindName("Heading")).Text = Strings.VerifyAccount;
        ((TextBlock)window.FindName("Account")).Text = Environment.UserDomainName + "\\" + Environment.UserName;
        ((TextBlock)window.FindName("Label")).Text = Strings.AccountPassword;
        ((TextBlock)window.FindName("Note")).Text = Strings.PasswordNote;
        var box = (PasswordBox)window.FindName("Secret");
        var error = (TextBlock)window.FindName("Error");
        var connect = (Button)window.FindName("Connect");
        connect.Content = Strings.Confirm;
        ((Button)window.FindName("Cancel")).Content = Strings.Cancel;
        SecureString result = null;
        connect.Click += async delegate
        {
            if (!connect.IsEnabled) return;
            var value = box.SecurePassword;
            if (value.Length == 0)
            {
                value.Dispose();
                error.Text = Strings.PasswordRequired;
                box.Focus();
                return;
            }
            connect.IsEnabled = box.IsEnabled = false;
            error.Text = "";
            int code = await Task.Run(() => Validate(value));
            if (!window.IsVisible) { value.Dispose(); return; }
            if (code != 0)
            {
                value.Dispose();
                box.Clear();
                error.Text = code == 1326 || code == 86
                    ? Strings.IncorrectPassword
                    : new Win32Exception(code).Message + " (" + code + ")";
                connect.IsEnabled = box.IsEnabled = true;
                box.Focus();
                return;
            }
            result = value;
            window.DialogResult = true;
        };
        window.ContentRendered += delegate { box.Focus(); };
        window.ShowDialog();
        box.Clear();
        if (result == null) throw new OperationCanceledException(Strings.LoginCanceled);
        return result;
    }

    // An inherited, anonymous pipe carries only UTF-16 units. Neither the password nor
    // a reusable encrypted copy goes into arguments, environment, JSON, or a file.
    public static void Send(Stream pipe, SecureString value)
    {
        IntPtr ptr = Marshal.SecureStringToGlobalAllocUnicode(value);
        try
        {
            for (int i = 0; i < value.Length * 2; i++) pipe.WriteByte(Marshal.ReadByte(ptr, i));
        }
        finally { Marshal.ZeroFreeGlobalAllocUnicode(ptr); }
    }

    public static SecureString Receive()
    {
        string handle = Environment.GetEnvironmentVariable("WAD_LOGIN_HANDLE");
        if (string.IsNullOrEmpty(handle)) return null;
        Environment.SetEnvironmentVariable("WAD_LOGIN_HANDLE", null);
        using (var pipe = new AnonymousPipeClientStream(PipeDirection.In, handle))
        {
            var result = new SecureString();
            try
            {
                int lo;
                while ((lo = pipe.ReadByte()) >= 0)
                {
                    int hi = pipe.ReadByte();
                    if (hi < 0 || result.Length >= 1024) throw new InvalidDataException();
                    result.AppendChar((char)(lo | (hi << 8)));
                }
                if (result.Length == 0) throw new InvalidDataException();
                result.MakeReadOnly();
                return result;
            }
            catch { result.Dispose(); throw; }
        }
    }
}
