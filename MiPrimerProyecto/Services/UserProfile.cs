using Microsoft.Maui.Storage;

namespace GoMad.Services;

/// <summary>
/// Datos de la persona que hace los pedidos. Se guardan en el propio teléfono.
/// </summary>
public sealed record UserProfile(string Name, string Phone, string PostalCode, string Street)
{
    /// <summary>Piso y puerta (opcional): «2º B» (pregunta 3.3).</summary>
    public string Floor { get; init; } = string.Empty;

    /// <summary>Indicaciones para llegar (opcional): urbanización, cómo llamar al timbre… (pregunta 3.3).</summary>
    public string Directions { get; init; } = string.Empty;

    // Claves de Preferences en un único sitio (no cambiarlas: se perderían los datos ya guardados).
    const string NameKey = "Name";
    const string PhoneKey = "Phone";
    const string PostalCodeKey = "PostalCode";
    const string StreetKey = "Street";
    const string FloorKey = "Floor";
    const string DirectionsKey = "Directions";
    const string IsFirstTimeKey = "IsFirstTime";

    /// <summary>true si la persona ya ha rellenado sus datos al menos una vez.</summary>
    public static bool IsRegistered => !Preferences.Default.Get(IsFirstTimeKey, true);

    public static UserProfile Load() => new(
        Preferences.Default.Get(NameKey, string.Empty),
        Preferences.Default.Get(PhoneKey, string.Empty),
        Preferences.Default.Get(PostalCodeKey, string.Empty),
        Preferences.Default.Get(StreetKey, string.Empty))
    {
        Floor = Preferences.Default.Get(FloorKey, string.Empty),
        Directions = Preferences.Default.Get(DirectionsKey, string.Empty),
    };

    public void Save()
    {
        Preferences.Default.Set(NameKey, Name);
        Preferences.Default.Set(PhoneKey, Phone);
        Preferences.Default.Set(PostalCodeKey, PostalCode);
        Preferences.Default.Set(StreetKey, Street);
        Preferences.Default.Set(FloorKey, Floor);
        Preferences.Default.Set(DirectionsKey, Directions);
        Preferences.Default.Set(IsFirstTimeKey, false);
    }

    /// <summary>Quita espacios sobrantes de todos los campos.</summary>
    public UserProfile Normalized() => new(
        CollapseSpaces(Name), CollapseSpaces(Phone), PostalCode.Trim(), CollapseSpaces(Street))
    {
        Floor = CollapseSpaces(Floor),
        Directions = CollapseSpaces(Directions),
    };

    /// <summary>«Calle Real 3, 2º B (CP 28260)».</summary>
    public string AddressDisplay => $"{Street}{(Floor.Length > 0 ? ", " + Floor : "")} (CP {PostalCode})";

    /// <summary>
    /// Comprueba los datos. Devuelve el primer campo incorrecto y un mensaje claro, o null si todo está bien.
    /// </summary>
    public (ProfileField Field, string Message)? Validate()
    {
        if (Name.Trim().Length < 2)
            return (ProfileField.Name, "Escribe tu nombre.");
        if (Phone.Count(char.IsDigit) < 9)
            return (ProfileField.Phone, "Escribe tu teléfono (al menos 9 números).");
        if (Phone.Any(c => !char.IsDigit(c) && c is not (' ' or '+' or '-' or '.' or '(' or ')')))
            return (ProfileField.Phone, "El teléfono solo puede tener números.");
        var postalCode = PostalCode.Trim();
        if (postalCode.Length != 5 || !postalCode.All(char.IsAsciiDigit))
            return (ProfileField.PostalCode, "El código postal debe tener 5 números.");
        if (Street.Trim().Length < 3)
            return (ProfileField.Street, "Escribe la calle y el número de tu casa.");
        if (Floor.Length > 40)
            return (ProfileField.Floor, "El piso y la puerta son demasiado largos.");
        if (Directions.Length > 300)
            return (ProfileField.Directions, "Las indicaciones son demasiado largas.");
        return null;
    }

    /// <summary>
    /// Teléfono agrupado de tres en tres ("612 345 678") para que se lea bien en pantalla
    /// y para que la voz lo diga como se dice en España y no como un número enorme.
    /// </summary>
    public static string FormatPhone(string phone)
    {
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        if (digits.Length == 0)
            return phone;

        var prefix = string.Empty;
        if (phone.TrimStart().StartsWith('+') && digits.Length > 9)
        {
            prefix = "+" + digits[..^9] + " ";
            digits = digits[^9..];
        }

        var groups = Enumerable.Range(0, (digits.Length + 2) / 3)
            .Select(i => digits.Substring(i * 3, Math.Min(3, digits.Length - i * 3)));
        return prefix + string.Join(' ', groups);
    }

    static string CollapseSpaces(string value) =>
        string.Join(' ', value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}

public enum ProfileField
{
    Name,
    Phone,
    PostalCode,
    Street,
    Floor,
    Directions,
}
