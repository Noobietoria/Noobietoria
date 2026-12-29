using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Noobietoria.Network;

/// <summary>Lớp HTTP thuần .NET (không phụ thuộc Godot) nên kiểm thử được ngoài engine.</summary>
public sealed class NoobietoriaApi : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;

    public NoobietoriaApi(Uri baseUrl)
    {
        _http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        })
        {
            BaseAddress = baseUrl,
            Timeout = TimeSpan.FromSeconds(15),
        };
    }

    /// <summary>Chỉ game server đặt; key và ID được gửi qua các header riêng của instance.</summary>
    public string? ServerKey { get; init; }
    public string? ServerId { get; init; }

    public Task<T> GetAsync<T>(string path, string? token = null, CancellationToken ct = default) =>
        SendAsync<T>(HttpMethod.Get, path, null, token, ct);

    public Task<T> PostAsync<T>(string path, object? body = null, string? token = null, CancellationToken ct = default) =>
        SendAsync<T>(HttpMethod.Post, path, body, token, ct);

    public Task<T> PatchAsync<T>(string path, object body, string? token = null, CancellationToken ct = default) =>
        SendAsync<T>(HttpMethod.Patch, path, body, token, ct);

    /// <summary>Tải dữ liệu nhị phân (asset trang phục/audio từ shop).</summary>
    public async Task<byte[]> GetBytesAsync(string path, string? token = null, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (token != null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        try
        {
            using var response = await _http.SendAsync(request, ct);
            if ((int)response.StatusCode is < 200 or >= 300)
                throw new ApiException((int)response.StatusCode, "http", $"Máy chủ trả lỗi {(int)response.StatusCode}.");
            return await response.Content.ReadAsByteArrayAsync(ct);
        }
        catch (ApiException) { throw; }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new ApiException(0, "network", "Không kết nối được máy chủ. Kiểm tra mạng rồi thử lại.");
        }
    }

    /// <summary>Tải ảnh từ URL ngoài (không đi qua API, ví dụ ảnh QR của SePay).</summary>
    public async Task<byte[]> GetExternalBytesAsync(string url, CancellationToken ct = default)
    {
        try
        {
            using var response = await _http.GetAsync(url, ct);
            if ((int)response.StatusCode is < 200 or >= 300)
                throw new ApiException((int)response.StatusCode, "http", $"Tải ảnh lỗi {(int)response.StatusCode}.");
            return await response.Content.ReadAsByteArrayAsync(ct);
        }
        catch (ApiException) { throw; }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new ApiException(0, "network", "Không tải được ảnh. Kiểm tra mạng rồi thử lại.");
        }
    }

    public async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, string? token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body != null)
            request.Content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");
        if (token != null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        if (ServerKey != null)
        {
            request.Headers.Add("X-Server-Key", ServerKey);
            if (ServerId != null) request.Headers.Add("X-Server-Id", ServerId);
        }

        int status;
        string text;
        try
        {
            using var response = await _http.SendAsync(request, ct);
            status = (int)response.StatusCode;
            text = await response.Content.ReadAsStringAsync(ct);
        }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new ApiException(0, "network", "Không kết nối được máy chủ. Kiểm tra mạng rồi thử lại.");
        }

        if (status is < 200 or >= 300)
        {
            var error = TryParse<ApiErrorBody>(text)?.Error;
            throw new ApiException(status, error?.Code ?? "http", error?.Message ?? $"Máy chủ trả lỗi {status}.");
        }

        if (status == 204) return default!;
        return TryParse<T>(text) ?? throw new ApiException(status, "bad_response", "Máy chủ trả dữ liệu không đọc được.");
    }

    private static T? TryParse<T>(string text)
    {
        try { return JsonSerializer.Deserialize<T>(text, Json); }
        catch (JsonException) { return default; }
    }

    public void Dispose() => _http.Dispose();
}
