namespace ShopFlow.Checkout;

/// <summary>
/// Which release this pod runs, and what is new in it. In real life that is a new image with other code in it.
/// Here it is configuration, so that a release costs you no build. For Kubernetes it is the same: another pod template.
/// </summary>
public sealed class Release
{
    public string Name { get; set; } = "local";

    /// <summary>This release replaces the card check for everybody. There is no flag around it.</summary>
    public bool ReplacesCardCheck { get; set; }

    /// <summary>This release forgot a null check. 5% of the requests crash.</summary>
    public bool Crashes { get; set; }
}
