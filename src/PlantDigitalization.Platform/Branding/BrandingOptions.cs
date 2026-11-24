namespace PlantDigitalization.Platform.Branding;

/// <summary>
/// White-label settings. A new customer is a change to this section and a logo
/// file in the branding folder, never a code change.
/// </summary>
public sealed class BrandingOptions
{
    public const string SectionName = "Branding";

    public string ProductName { get; set; } = "Plant Digitalization";
    public CustomerBranding Customer { get; set; } = new();
    public VendorBranding Vendor { get; set; } = new();
    /// <summary>Menu pages left out of the navigation for this installation, for example "audit", "organisation", "health". The pages still work.</summary>
    public string[] HiddenPages { get; set; } = [];
}

public sealed class CustomerBranding
{
    /// <summary>Display name shown in the header, for example "YKK India Pvt. Ltd.".</summary>
    public string Name { get; set; } = "";
    public string ShortName { get; set; } = "";
    public string Site { get; set; } = "";
    public string Department { get; set; } = "";
    /// <summary>File name inside the branding folder, for example "customer-logo.png".</summary>
    public string LogoFile { get; set; } = "";
    public string PrimaryColor { get; set; } = "#0072BC";
}

public sealed class VendorBranding
{
    public string Name { get; set; } = "Tracium";
    public string LegalSuffix { get; set; } = "Technologies Pvt Ltd";
    public string LogoFile { get; set; } = "tracium-logo.svg";
    public string Website { get; set; } = "https://traciumtech.com";
    public string SupportEmail { get; set; } = "contact@traciumtech.com";

    public string FullName => string.IsNullOrWhiteSpace(LegalSuffix) ? Name : $"{Name} {LegalSuffix}";
}
