using System.Text.Json;
using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;

namespace SrtTranslater;

public sealed class SrtTranslator
{
    private readonly Kernel _kernel;
    private readonly IChatCompletionService _chat;
    private static readonly object _logLock = new();

    public SrtTranslator(Kernel kernel, IChatCompletionService chat)
    {
        _kernel = kernel;
        _chat = chat;
    }

    private static void Log(string msg)
    {
        lock (_logLock)
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {msg}");
        }
    }

    /// <summary>
    /// 批量+并行翻译。并发度由环境变量 DEEPSEEK_MAX_CONCURRENCY 控制（默认 32）。
    /// </summary>
    public async Task<string> TranslateAsync(string srtContent, double offsetSeconds = 0, CancellationToken ct = default)
    {
        var swTotal = Stopwatch.StartNew();
        var blocks = SrtParser.Parse(srtContent);
        Log($"解析字幕块数: {blocks.Count}");

        var translations = new ConcurrentDictionary<int, string>();
        var batchList = BuildBatches(blocks).ToList();
        Log($"批次数: {batchList.Count}");

        int maxConcurrency = ParseInt(Environment.GetEnvironmentVariable("DEEPSEEK_MAX_CONCURRENCY"), 32);
        if (maxConcurrency < 1) maxConcurrency = 1;
        Log($"并发度: {maxConcurrency}");

        using var semaphore = new SemaphoreSlim(maxConcurrency);
        var tasks = new List<Task>();
        int completedBatches = 0;

        for (int batchIndex = 0; batchIndex < batchList.Count; batchIndex++)
        {
            var localBatchIndex = batchIndex;
            var batch = batchList[localBatchIndex];
            await semaphore.WaitAsync(ct);
            tasks.Add(Task.Run(async () =>
            {
                var sw = Stopwatch.StartNew();
                try
                {
                    Log($"开始批次 {localBatchIndex + 1}/{batchList.Count} (项: {batch.Count}, 总字符≈{batch.Sum(b => b.OriginalText.Length)})");
                    var chat = new ChatHistory();
                    chat.AddSystemMessage("你是一个专业的字幕翻译助手。要求:\n1) 保留人名、专有名词原文或常见中文译名；\n2) 口语化自然；\n3) 不要添加任何解释；\n4) 如果原文像噪声/无意义就原样返回；\n5) 只输出严格 JSON 数组，无前后多余文本。格式示例: [{\\\"i\\\":1,\\\"t\\\":\\\"翻译\\\"}]，不要省略任何条目。");
                    chat.AddUserMessage(BuildBatchPrompt(batch));

                    var list = await _chat.GetChatMessageContentsAsync(chat, null, _kernel, ct);
                    var content = list.FirstOrDefault()?.Content ?? string.Empty;
                    var parsed = ParseBatchResult(content);
                    foreach (var kv in parsed)
                    {
                        translations[kv.Key] = kv.Value;
                    }
                    int done = Interlocked.Increment(ref completedBatches);
                    Log($"完成批次 {localBatchIndex + 1}/{batchList.Count} 用时 {sw.ElapsedMilliseconds}ms，解析到 {parsed.Count} 条。进度: {done}/{batchList.Count}");
                }
                catch (Exception ex)
                {
                    Log($"批次 {localBatchIndex + 1} 失败: {ex.Message}");
                }
                finally
                {
                    semaphore.Release();
                }
            }, ct));
        }

        await Task.WhenAll(tasks);
        Log($"所有批次完成，总用时 {swTotal.Elapsed}。");

        var resultPairs = blocks.Select(b => (b, translations.TryGetValue(b.Index, out var t) ? t : b.OriginalText));
        return SrtParser.Rebuild(resultPairs, offsetSeconds);
    }

    private static IEnumerable<List<SrtBlock>> BuildBatches(List<SrtBlock> blocks, int maxChars = 6000, int maxItems = 40)
    {
        var current = new List<SrtBlock>();
        int charCount = 0;
        foreach (var b in blocks)
        {
            var text = b.OriginalText;
            var addLen = text.Length;
            if (current.Count > 0 && (charCount + addLen > maxChars || current.Count >= maxItems))
            {
                yield return current;
                current = new List<SrtBlock>();
                charCount = 0;
            }
            current.Add(b);
            charCount += addLen;
        }
        if (current.Count > 0) yield return current;
    }

    private static string BuildBatchPrompt(List<SrtBlock> batch)
    {
        var items = batch.Select(b => new { i = b.Index, t = b.OriginalText.Replace("\r", "").Trim() });
        var json = JsonSerializer.Serialize(items, new JsonSerializerOptions { WriteIndented = false });
        return $"请翻译以下字幕数组中 t 字段到简体中文，保持 i 不变，返回 JSON 数组：{json}";
    }

    private static List<KeyValuePair<int, string>> ParseBatchResult(string raw)
    {
        var list = new List<KeyValuePair<int, string>>();
        if (string.IsNullOrWhiteSpace(raw)) return list;
        int start = raw.IndexOf('[');
        int end = raw.LastIndexOf(']');
        if (start < 0 || end <= start) return list;
        var jsonSegment = raw[start..(end + 1)];
        try
        {
            using var doc = JsonDocument.Parse(jsonSegment);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                int? i = null;
                string? t = null;
                if (el.TryGetProperty("i", out var vi) && vi.ValueKind == JsonValueKind.Number) i = vi.GetInt32();
                if (el.TryGetProperty("t", out var vt)) t = vt.GetString();
                if (i.HasValue && t is not null)
                {
                    list.Add(new KeyValuePair<int, string>(i.Value, t.Trim()));
                }
            }
        }
        catch (Exception e)
        {
            Log($"解析批次结果失败: {e.Message}");
        }
        return list;
    }

    private static int ParseInt(string? v, int def) => int.TryParse(v, out var x) ? x : def;
}
