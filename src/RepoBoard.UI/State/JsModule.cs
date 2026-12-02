using Microsoft.JSInterop;

namespace RepoBoard.UI.State;

/// <summary>
/// An ES module of <c>wwwroot/js</c> for one component, taken from FerretSharp (<c>JsModule</c>, review 3.31.0 B9 there):
/// imported on first use; once disposed, no import happens and calls do nothing – also a call whose import was still on
/// its way. A page or component that went away meanwhile is no error; disposing never throws.
/// </summary>
public class JsModule(IJSRuntime js, string path) : IAsyncDisposable
{
    private IJSObjectReference? _module;

    protected bool IsDisposed { get; private set; }

    /// <returns>The result; default once disposed or gone while it ran.</returns>
    public async ValueTask<T> InvokeAsync<T>(string identifier, params object?[]? args)
    {
        if (await ModuleAsync() is { } module)
        {
            try
            {
                return await module.InvokeAsync<T>(identifier, args);
            }
            catch (Exception ex) when (Gone(ex))
            {
            }
        }

        return default!;
    }

    public async ValueTask DisposeAsync()
    {
        IsDisposed = true;
        GC.SuppressFinalize(this);
        if (_module is not { } module)
        {
            return;
        }

        _module = null;
        await QuietlyDisposeAsync(module);
    }

    /// <summary>The page went away, or the component did while the call ran.</summary>
    private bool Gone(Exception ex) => ex is JSDisconnectedException || PageReloaded(ex) || (IsDisposed && ex is ObjectDisposedException or JSException);

    /// <summary>
    /// The page was loaded anew ("Reload" of the error bar): a call on a JS object of the old page ends with "JS object
    /// instance with ID … does not exist" – a <see cref="JSException"/>, not a <see cref="JSDisconnectedException"/>.
    /// </summary>
    internal static bool PageReloaded(Exception ex) =>
        ex is JSException { Message: var message }
        && message.Contains("JS object instance with ID", StringComparison.Ordinal)
        && message.Contains("does not exist", StringComparison.Ordinal);

    private async ValueTask<IJSObjectReference?> ModuleAsync()
    {
        if (_module is null && !IsDisposed)
        {
            IJSObjectReference module;
            try
            {
                module = await js.InvokeAsync<IJSObjectReference>("import", path);
            }
            catch (Exception ex) when (Gone(ex))
            {
                return null;
            }

            if (IsDisposed || _module is not null)
            {
                await QuietlyDisposeAsync(module); // disposed meanwhile, or a parallel call imported it first
            }
            else
            {
                _module = module;
            }
        }

        return IsDisposed ? null : _module;
    }

    private static async ValueTask QuietlyDisposeAsync(IJSObjectReference module)
    {
        try
        {
            await module.DisposeAsync();
        }
        catch (Exception ex) when (ex is JSDisconnectedException or ObjectDisposedException or JSException)
        {
            // the page is gone
        }
    }
}

/// <summary>
/// <c>dom.js</c>: what Blazor cannot do on its own – dragging a group or a repository onto a header or a row (WP-11, repository
/// order), the window's size and a place for a menu, the keys of a menu (WP-27).
/// </summary>
public sealed class DomModule(IJSRuntime js) : JsModule(js, "./_content/RepoBoard.UI/js/dom.js");

/// <summary>
/// ↑ and ↓ on a file of a list (marked <c>data-list-keys</c>) below <c>root</c> go to the next file and show its diff (WP-29,
/// dom.js listKeys). Installed once per opened row or detail view: the listener sits on that element, the lists inside it come
/// and go with the status.
/// </summary>
public static class ListKeys
{
    public static async Task InstallAsync(IJSRuntime js, Microsoft.AspNetCore.Components.ElementReference root)
    {
        await using var dom = new DomModule(js);
        await dom.InvokeAsync<object?>("listKeys", root);
    }
}

/// <summary>
/// The detail view takes the focus back when it fell to the body – a question closed, the focused button went with the status –
/// so Esc still goes back to the board (WP-29, dom.js pageKeys). Installed once per detail view; gone with it.
/// </summary>
public static class PageKeys
{
    public static async Task InstallAsync(IJSRuntime js, Microsoft.AspNetCore.Components.ElementReference root)
    {
        await using var dom = new DomModule(js);
        await dom.InvokeAsync<object?>("pageKeys", root);
    }
}
