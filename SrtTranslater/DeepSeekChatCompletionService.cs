using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;

namespace SrtTranslater;

public sealed class DeepSeekChatCompletionService : IChatCompletionService
{
    private readonly HttpClient _httpClient;
    private readonly string _apiKey;
    private readonly string _model;
    private readonly JsonSerializerOptions _jsonOptions;

    public DeepSeekChatCompletionService(string apiKey, string? model = null, HttpClient? httpClient = null)
    {
        _apiKey = apiKey ?? throw new ArgumentNullException(nameof(apiKey));
        _model = model ?? "deepseek-chat";
        _httpClient = httpClient ?? new HttpClient { BaseAddress = new Uri(Environment.GetEnvironmentVariable("DEEPSEEK_BASE_URL") ?? "https://api.deepseek.com/") };
        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
    }

    public IReadOnlyDictionary<string, object?> Attributes { get; } = new Dictionary<string, object?>();

    public async Task<IReadOnlyList<ChatMessageContent>> GetChatMessageContentsAsync(
        ChatHistory chat,
        PromptExecutionSettings? requestSettings = null,
        Kernel? kernel = null,
        CancellationToken cancellationToken = default)
    {
        var request = new DeepSeekRequest
        {
            Model = _model,
            Temperature = 1.3f
        };

        foreach (var msg in chat)
        {
            request.Messages.Add(new DeepSeekMessage
            {
                Role = msg.Role.Label switch
                {
                    "system" => "system",
                    "assistant" => "assistant",
                    _ => "user"
                },
                Content = msg.Content ?? string.Empty
            });
        }

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "v1/chat/completions")
        {
            Content = new StringContent(JsonSerializer.Serialize(request, _jsonOptions), Encoding.UTF8, "application/json")
        };
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);

        using var response = await _httpClient.SendAsync(httpRequest, cancellationToken);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        response.EnsureSuccessStatusCode();
        var completion = JsonSerializer.Deserialize<DeepSeekResponse>(json, _jsonOptions)
            ?? throw new InvalidOperationException("Empty DeepSeek response");

        var content = completion.Choices.FirstOrDefault()?.Message?.Content ?? string.Empty;
        return new List<ChatMessageContent>
        {
            new ChatMessageContent(AuthorRole.Assistant, content, modelId: _model)
        };
    }

    public async IAsyncEnumerable<StreamingChatMessageContent> GetStreamingChatMessageContentsAsync(
        ChatHistory chat,
        PromptExecutionSettings? requestSettings = null,
        Kernel? kernel = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // Streaming Œ¥ µœ÷
        yield break;
    }

    #region DTOs
    private sealed class DeepSeekRequest
    {
        [JsonPropertyName("model")] public string Model { get; set; } = string.Empty;
        [JsonPropertyName("messages")] public List<DeepSeekMessage> Messages { get; set; } = new();
        [JsonPropertyName("temperature")] public float Temperature { get; set; } = 0.2f;
    }

    private sealed class DeepSeekMessage
    {
        [JsonPropertyName("role")] public string Role { get; set; } = string.Empty;
        [JsonPropertyName("content")] public string Content { get; set; } = string.Empty;
    }

    private sealed class DeepSeekResponse
    {
        [JsonPropertyName("choices")] public List<DeepSeekChoice> Choices { get; set; } = new();
    }

    private sealed class DeepSeekChoice
    {
        [JsonPropertyName("message")] public DeepSeekMessage Message { get; set; } = new();
    }
    #endregion
}
