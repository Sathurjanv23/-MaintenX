namespace MaintenX.Api.Domain.Facilities;

using System.Text.RegularExpressions;
using MaintenX.Api.Domain.Tenants;

/// <summary>
/// Top-level tenant-owned physical site or campus aggregate.
/// </summary>
public sealed class Site : ITenantEntity
{
    public const int MaxCodeLength = 32;
    public const int MaxNameLength = 150;
    public const int MaxDescriptionLength = 1000;
    public const int MaxAddressLength = 250;
    public const int MaxCityLength = 100;
    public const int MaxStateProvinceLength = 100;
    public const int MaxPostalCodeLength = 32;
    public const int MaxCountryLength = 100;
    public const int MaxTimeZoneIdLength = 100;
    public const int MaxContactNameLength = 150;
    public const int MaxContactEmailLength = 256;
    public const int MaxContactPhoneLength = 40;

    private static readonly Regex CodePattern = new(
        @"^[A-Z0-9][A-Z0-9\-_]{0,31}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public string? AddressLine1 { get; private set; }
    public string? City { get; private set; }
    public string? StateProvince { get; private set; }
    public string? PostalCode { get; private set; }
    public string? Country { get; private set; }
    public string TimeZoneId { get; private set; } = "UTC";
    public string? ContactName { get; private set; }
    public string? ContactEmail { get; private set; }
    public string? ContactPhone { get; private set; }
    public FacilityLifecycleStatus Status { get; private set; } = FacilityLifecycleStatus.Active;
    public DateTime? ArchivedAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }

    public Site()
    {
    }

    public static string NormalizeAndValidateCode(string code, string paramName = "code")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code, paramName);
        var normalized = code.Trim().ToUpperInvariant();
        if (normalized.Length > MaxCodeLength || !CodePattern.IsMatch(normalized))
        {
            throw new ArgumentException(
                $"Code '{normalized}' must be 1-{MaxCodeLength} uppercase alphanumeric characters, hyphens, or underscores, starting with alphanumeric.",
                paramName);
        }

        return normalized;
    }

    public static string ValidateRequiredText(string value, int maxLength, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, paramName);
        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException($"{paramName} cannot exceed {maxLength} characters.", paramName);
        }

        return trimmed;
    }

    public static string? ValidateOptionalText(string? value, int maxLength, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException($"{paramName} cannot exceed {maxLength} characters.", paramName);
        }

        return trimmed;
    }

    public static Site Create(
        Guid tenantId,
        string code,
        string name,
        string? description = null,
        string? addressLine1 = null,
        string? city = null,
        string? stateProvince = null,
        string? postalCode = null,
        string? country = null,
        string? timeZoneId = null,
        string? contactName = null,
        string? contactEmail = null,
        string? contactPhone = null,
        DateTime? utcNow = null)
    {
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("TenantId cannot be empty.", nameof(tenantId));
        }

        var now = utcNow ?? DateTime.UtcNow;
        var tz = string.IsNullOrWhiteSpace(timeZoneId)
            ? "UTC"
            : ValidateRequiredText(timeZoneId, MaxTimeZoneIdLength, nameof(timeZoneId));

        return new Site
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = NormalizeAndValidateCode(code, nameof(code)),
            Name = ValidateRequiredText(name, MaxNameLength, nameof(name)),
            Description = ValidateOptionalText(description, MaxDescriptionLength, nameof(description)),
            AddressLine1 = ValidateOptionalText(addressLine1, MaxAddressLength, nameof(addressLine1)),
            City = ValidateOptionalText(city, MaxCityLength, nameof(city)),
            StateProvince = ValidateOptionalText(stateProvince, MaxStateProvinceLength, nameof(stateProvince)),
            PostalCode = ValidateOptionalText(postalCode, MaxPostalCodeLength, nameof(postalCode)),
            Country = ValidateOptionalText(country, MaxCountryLength, nameof(country)),
            TimeZoneId = tz,
            ContactName = ValidateOptionalText(contactName, MaxContactNameLength, nameof(contactName)),
            ContactEmail = ValidateOptionalText(contactEmail, MaxContactEmailLength, nameof(contactEmail)),
            ContactPhone = ValidateOptionalText(contactPhone, MaxContactPhoneLength, nameof(contactPhone)),
            Status = FacilityLifecycleStatus.Active,
            ArchivedAtUtc = null,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            Version = 1
        };
    }

    public bool UpdateMetadata(
        string name,
        string? description,
        string? addressLine1,
        string? city,
        string? stateProvince,
        string? postalCode,
        string? country,
        string? timeZoneId,
        string? contactName,
        string? contactEmail,
        string? contactPhone,
        DateTime utcNow)
    {
        if (Status != FacilityLifecycleStatus.Active)
        {
            throw new InvalidOperationException($"Archived site '{Id}' cannot be modified until restored.");
        }

        var nextName = ValidateRequiredText(name, MaxNameLength, nameof(name));
        var nextDesc = ValidateOptionalText(description, MaxDescriptionLength, nameof(description));
        var nextAddr = ValidateOptionalText(addressLine1, MaxAddressLength, nameof(addressLine1));
        var nextCity = ValidateOptionalText(city, MaxCityLength, nameof(city));
        var nextState = ValidateOptionalText(stateProvince, MaxStateProvinceLength, nameof(stateProvince));
        var nextPostal = ValidateOptionalText(postalCode, MaxPostalCodeLength, nameof(postalCode));
        var nextCountry = ValidateOptionalText(country, MaxCountryLength, nameof(country));
        var nextTz = string.IsNullOrWhiteSpace(timeZoneId)
            ? TimeZoneId
            : ValidateRequiredText(timeZoneId, MaxTimeZoneIdLength, nameof(timeZoneId));
        var nextContactName = ValidateOptionalText(contactName, MaxContactNameLength, nameof(contactName));
        var nextContactEmail = ValidateOptionalText(contactEmail, MaxContactEmailLength, nameof(contactEmail));
        var nextContactPhone = ValidateOptionalText(contactPhone, MaxContactPhoneLength, nameof(contactPhone));

        if (Name == nextName &&
            Description == nextDesc &&
            AddressLine1 == nextAddr &&
            City == nextCity &&
            StateProvince == nextState &&
            PostalCode == nextPostal &&
            Country == nextCountry &&
            TimeZoneId == nextTz &&
            ContactName == nextContactName &&
            ContactEmail == nextContactEmail &&
            ContactPhone == nextContactPhone)
        {
            return false;
        }

        Name = nextName;
        Description = nextDesc;
        AddressLine1 = nextAddr;
        City = nextCity;
        StateProvince = nextState;
        PostalCode = nextPostal;
        Country = nextCountry;
        TimeZoneId = nextTz;
        ContactName = nextContactName;
        ContactEmail = nextContactEmail;
        ContactPhone = nextContactPhone;
        UpdatedAtUtc = utcNow;
        Version++;
        return true;
    }

    public bool Archive(DateTime utcNow)
    {
        if (Status == FacilityLifecycleStatus.Archived)
        {
            return false;
        }

        Status = FacilityLifecycleStatus.Archived;
        ArchivedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
        Version++;
        return true;
    }

    public bool Restore(DateTime utcNow)
    {
        if (Status == FacilityLifecycleStatus.Active)
        {
            return false;
        }

        Status = FacilityLifecycleStatus.Active;
        ArchivedAtUtc = null;
        UpdatedAtUtc = utcNow;
        Version++;
        return true;
    }
}
