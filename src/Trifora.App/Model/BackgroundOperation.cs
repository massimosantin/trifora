namespace Trifora.App.Model;

/// <summary>An operation going on in the background: what it is, how far it got, how to stop it.</summary>
/// <remarks>As a row of Bifora's Operations in Progress panel (<c>Operations.swift</c>).</remarks>
public sealed class BackgroundOperation(string title, Action cancel)
{
    public string Title { get; } = title;
    public double? Fraction { get; private set; }
    public string CurrentName { get; private set; } = "";
    public bool IsCancelling { get; private set; }

    public event Action? Changed;

    public void Update(double? fraction, string currentName)
    {
        Fraction = fraction;
        CurrentName = currentName;
        Changed?.Invoke();
    }

    public void Cancel()
    {
        IsCancelling = true;
        cancel();
        Changed?.Invoke();
    }
}
