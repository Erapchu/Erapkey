namespace Erapkey.Web.Services;

/// <summary>Short notices at the bottom of the page ("Пароль скопирован"), shown by MainLayout.</summary>
public sealed class Notifier
{
    private int _version;

    public event Action? Changed;

    public string? Text { get; private set; }

    public async Task ShowAsync(string text)
    {
        Text = text;
        var version = ++_version;
        Changed?.Invoke();
        await Task.Delay(TimeSpan.FromSeconds(2.5));
        if (version == _version)
        {
            Text = null;
            Changed?.Invoke();
        }
    }
}
