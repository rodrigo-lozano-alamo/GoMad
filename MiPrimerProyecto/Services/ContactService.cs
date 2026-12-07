using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Maui.Storage;

namespace GoMad.Services;

// Contactos de emergencia (pregunta 7.1). Mismo funcionamiento que en la versión web y en GoMad.Server/Contacts.cs:
//   1. La persona tiene un «identificador GoMad» de 8 letras y números (p. ej. 7KQ4-X9PA) y una clave que solo guarda su teléfono.
//   2. Un familiar o vecino, desde su propio teléfono («Soy contacto de emergencias»), escribe su nombre, su teléfono y
//      ese identificador.
//   3. La persona acepta o rechaza la solicitud. Los contactos aceptados aparecen al voluntario que lleva su pedido,
//      para llamarles si no abre la puerta (protocolo de la pregunta 6.4).

public sealed record BeneficiaryCredentials(string Id, string Token);
public sealed record NewBeneficiary(string? Name);
public sealed record ContactDecision(bool Accept);
public sealed record NewContactRequest(string BeneficiaryId, string Name, string Phone);

/// <summary>Un contacto de la persona (solicitud pendiente o aceptada).</summary>
public sealed record ContactView(Guid Id, string Name, string Phone, string Status, DateTime CreatedAt)
{
    [JsonIgnore] public bool IsPending => Status == "pendiente";
    [JsonIgnore] public bool IsAccepted => Status == "aceptado";
    [JsonIgnore] public string PhoneDisplay => UserProfile.FormatPhone(Phone);
    [JsonIgnore] public string StatusDisplay => IsAccepted ? "✔ Es tu contacto de emergencia" : "⏳ Quiere ser tu contacto de emergencia";
}

/// <summary>Solicitud que ha hecho este teléfono como familiar (para consultar después cómo va).</summary>
public sealed record ContactRequestCredentials(Guid Id, string Token, string BeneficiaryId, DateTime CreatedAt);

public sealed record ContactRequestStatus(string Status, string? BeneficiaryName);

public enum ContactRequestResult { Sent, NotFound, TooMany, Unreachable }

public static class ContactService
{
    const string BeneficiaryStorage = "GoMadBeneficiary";
    const string RequestsStorage = "GoMadContactRequests";
    static HttpClient Http => Api.Http;

    // ───────────── La persona que pide ─────────────

    /// <summary>Su identificador GoMad, si ya lo tiene (no lo crea).</summary>
    public static async Task<BeneficiaryCredentials?> GetBeneficiaryAsync()
    {
        var json = await ReadSecretAsync(BeneficiaryStorage);
        try
        {
            return string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize(json, OrderJsonContext.Default.BeneficiaryCredentials);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Su identificador GoMad; si no lo tiene, lo pide al servidor. Null si no hay conexión.</summary>
    public static async Task<BeneficiaryCredentials?> EnsureBeneficiaryAsync(string? name)
    {
        if (await GetBeneficiaryAsync() is { } existing)
            return existing;
        if (!Api.HasServer)
            return null;
        try
        {
            using var response = await Http.PostAsJsonAsync($"{Api.BaseUrl}/contactos/beneficiarios", new NewBeneficiary(name),
                OrderJsonContext.Default.NewBeneficiary);
            if (!response.IsSuccessStatusCode)
                return null;
            var created = await Api.ReadAsync(response, OrderJsonContext.Default.BeneficiaryCredentials);
            if (created is null)
                return null;
            await WriteSecretAsync(BeneficiaryStorage, JsonSerializer.Serialize(created, OrderJsonContext.Default.BeneficiaryCredentials));
            return created;
        }
        catch (Exception ex) when (Api.IsNetworkError(ex))
        {
            Debug.WriteLine($"[ContactService] No se pudo crear el identificador: {ex.Message}");
            return null;
        }
    }

    /// <summary>Sus contactos (pendientes y aceptados). Null si no hay conexión o no tiene identificador.</summary>
    public static async Task<List<ContactView>?> GetContactsAsync()
    {
        if (!Api.HasServer || await GetBeneficiaryAsync() is not { } me)
            return null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{Api.BaseUrl}/contactos/beneficiarios/{me.Id}");
            request.Headers.Add("X-Beneficiary-Token", me.Token);
            using var response = await Http.SendAsync(request);
            return response.IsSuccessStatusCode ? await Api.ReadAsync(response, OrderJsonContext.Default.ListContactView) : null;
        }
        catch (Exception ex) when (Api.IsNetworkError(ex))
        {
            Debug.WriteLine($"[ContactService] No se pudieron leer los contactos: {ex.Message}");
            return null;
        }
    }

    /// <summary>Acepta o rechaza una solicitud (rechazar una ya aceptada la quita). false si no hay conexión.</summary>
    public static async Task<bool> DecideAsync(ContactView contact, bool accept)
    {
        if (await GetBeneficiaryAsync() is not { } me)
            return false;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Patch, $"{Api.BaseUrl}/contactos/beneficiarios/{me.Id}/solicitudes/{contact.Id}")
            {
                Content = JsonContent.Create(new ContactDecision(accept), OrderJsonContext.Default.ContactDecision),
            };
            request.Headers.Add("X-Beneficiary-Token", me.Token);
            using var response = await Http.SendAsync(request);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (Api.IsNetworkError(ex))
        {
            Debug.WriteLine($"[ContactService] No se pudo guardar la decisión: {ex.Message}");
            return false;
        }
    }

    /// <summary>«Borrar mis datos»: su identificador y todos sus contactos. true si no tenía o se ha borrado.</summary>
    public static async Task<bool> DeleteBeneficiaryAsync()
    {
        if (await GetBeneficiaryAsync() is not { } me)
            return true;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, $"{Api.BaseUrl}/contactos/beneficiarios/{me.Id}");
            request.Headers.Add("X-Beneficiary-Token", me.Token);
            using var response = await Http.SendAsync(request);
            // 401: el servidor ya no lo tiene (o la clave no vale): no hay nada más que borrar allí.
            return response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.Unauthorized;
        }
        catch (Exception ex) when (Api.IsNetworkError(ex))
        {
            Debug.WriteLine($"[ContactService] No se pudo borrar el identificador: {ex.Message}");
            return false;
        }
    }

    /// <summary>«7KQ4X9PA» → «7KQ4-X9PA» (más fácil de leer y de dictar).</summary>
    public static string FormatId(string id) => id.Length == 8 ? $"{id[..4]}-{id[4..]}" : id;

    /// <summary>Quita espacios y guiones y pasa a mayúsculas: «7kq4 x9pa» → «7KQ4X9PA».</summary>
    public static string NormalizeId(string? value) => string.Concat((value ?? "").Where(char.IsAsciiLetterOrDigit)).ToUpperInvariant();

    // ───────────── El familiar o vecino ─────────────

    public static async Task<ContactRequestResult> SendRequestAsync(string beneficiaryId, string name, string phone)
    {
        if (!Api.HasServer)
            return ContactRequestResult.Unreachable;
        try
        {
            using var response = await Http.PostAsJsonAsync($"{Api.BaseUrl}/contactos/solicitudes",
                new NewContactRequest(NormalizeId(beneficiaryId), name.Trim(), phone.Trim()), OrderJsonContext.Default.NewContactRequest);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return ContactRequestResult.NotFound;
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                return ContactRequestResult.TooMany;
            if (!response.IsSuccessStatusCode)
                return response.StatusCode == HttpStatusCode.BadRequest ? ContactRequestResult.NotFound : ContactRequestResult.Unreachable;

            var created = await Api.ReadAsync(response, OrderJsonContext.Default.BeneficiaryCredentials); // {id, token}
            if (created is null || !Guid.TryParse(created.Id, out var requestId))
                return ContactRequestResult.Unreachable;
            var list = await GetMyRequestsAsync();
            list.Insert(0, new ContactRequestCredentials(requestId, created.Token, NormalizeId(beneficiaryId), DateTime.UtcNow));
            await WriteSecretAsync(RequestsStorage, JsonSerializer.Serialize(list, OrderJsonContext.Default.ListContactRequestCredentials));
            return ContactRequestResult.Sent;
        }
        catch (Exception ex) when (Api.IsNetworkError(ex))
        {
            Debug.WriteLine($"[ContactService] No se pudo enviar la solicitud: {ex.Message}");
            return ContactRequestResult.Unreachable;
        }
    }

    /// <summary>Las solicitudes que ha hecho este teléfono, de la más reciente a la más antigua.</summary>
    public static async Task<List<ContactRequestCredentials>> GetMyRequestsAsync()
    {
        var json = await ReadSecretAsync(RequestsStorage);
        try
        {
            return string.IsNullOrEmpty(json) ? [] : JsonSerializer.Deserialize(json, OrderJsonContext.Default.ListContactRequestCredentials) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Cómo va una solicitud. Null si no hay conexión o ya no existe.</summary>
    public static async Task<ContactRequestStatus?> GetRequestStatusAsync(ContactRequestCredentials request)
    {
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Get, $"{Api.BaseUrl}/contactos/solicitudes/{request.Id}");
            message.Headers.Add("X-Contact-Token", request.Token);
            using var response = await Http.SendAsync(message);
            return response.IsSuccessStatusCode ? await Api.ReadAsync(response, OrderJsonContext.Default.ContactRequestStatus) : null;
        }
        catch (Exception ex) when (Api.IsNetworkError(ex))
        {
            return null;
        }
    }

    // Se guardan cifrados (SecureStorage); si el teléfono no lo permite, en las preferencias de la app.
    static async Task<string?> ReadSecretAsync(string name)
    {
        try
        {
            if (await SecureStorage.Default.GetAsync(name) is { Length: > 0 } value)
                return value;
        }
        catch (Exception)
        {
        }
        return Preferences.Default.Get<string?>(name, null);
    }

    static async Task WriteSecretAsync(string name, string value)
    {
        try
        {
            await SecureStorage.Default.SetAsync(name, value);
        }
        catch (Exception)
        {
            Preferences.Default.Set(name, value);
        }
    }
}
