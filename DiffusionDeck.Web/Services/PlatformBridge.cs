using Microsoft.JSInterop;

namespace DiffusionDeck.Web.Services;

public interface IPlatformBridge
{
    ValueTask CopyTextAsync(string text);
    ValueTask ShowShutdownScreenAsync(string title, string message);
}

public class PlatformBridge : IPlatformBridge
{
    private readonly IJSRuntime _js;

    public PlatformBridge(IJSRuntime js)
    {
        _js = js;
    }

    public async ValueTask CopyTextAsync(string text)
    {
        await _js.InvokeVoidAsync("dtBridge.copyText", text);
    }

    public async ValueTask ShowShutdownScreenAsync(string title, string message)
    {
        await _js.InvokeVoidAsync("dtBridge.showShutdownScreen", title, message);
    }
}
