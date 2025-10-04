using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using SrtTranslater;

// 自动批量翻译当前目录下所有 .srt 文件，输出同名 .zh.srt 或仅调整时间轴生成 .offset.srt

// 配置加载
IConfiguration configuration = new ConfigurationBuilder()
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
    .Build();

var apiKey = configuration["DeepSeek:ApiKey"] ?? Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY");
var model = configuration["DeepSeek:Model"] ?? "deepseek-chat";
// 配置中仍然使用秒为单位 (向后兼容)，控制台输入毫秒。
var offsetStrConfig = configuration["Subtitle:OffsetSeconds"] ?? Environment.GetEnvironmentVariable("OFFSET_SECONDS");
Console.Write("请输入时间偏移毫秒(可为负, 回车使用配置/默认0): ");
var inputOffsetMs = Console.ReadLine();

double offsetSeconds = 0;
if (!string.IsNullOrWhiteSpace(inputOffsetMs) && double.TryParse(inputOffsetMs.Trim(), out var ms))
{
    offsetSeconds = ms / 1000.0;
}
else if (double.TryParse(offsetStrConfig, out var offSec))
{
    offsetSeconds = offSec; // 旧配置按秒
}

Console.Write("是否仅调整时间不翻译? (y/N): ");
var offsetOnlyAnswer = Console.ReadLine();
bool offsetOnly = !string.IsNullOrWhiteSpace(offsetOnlyAnswer) && offsetOnlyAnswer.Trim().Equals("y", StringComparison.OrdinalIgnoreCase);

var dir = Directory.GetCurrentDirectory();
var allSrt = Directory.EnumerateFiles(dir, "*.srt", SearchOption.TopDirectoryOnly)
    .Where(p => !p.EndsWith(".zh.srt", StringComparison.OrdinalIgnoreCase) && !p.EndsWith(".translated.srt", StringComparison.OrdinalIgnoreCase) && !p.EndsWith(".offset.srt", StringComparison.OrdinalIgnoreCase))
    .OrderBy(p => p)
    .ToList();

if (allSrt.Count == 0)
{
    Console.WriteLine("当前目录没有待处理的 .srt 文件");
    return;
}

Console.WriteLine($"发现 {allSrt.Count} 个 .srt 文件，模式: {(offsetOnly ? "仅时间调整" : "翻译+调整")}, 时间偏移: {offsetSeconds * 1000:F0} 毫秒");

Kernel? kernel = null;
SrtTranslator? translator = null;
if (!offsetOnly)
{
    if (string.IsNullOrWhiteSpace(apiKey) || apiKey == "YOUR_KEY_HERE")
    {
        Console.WriteLine("缺少 DeepSeek API Key，无法进行翻译。退出。");
        return;
    }
    var kernelBuilder = Kernel.CreateBuilder();
    var deepSeek = new DeepSeekChatCompletionService(apiKey, model);
    kernelBuilder.Services.AddSingleton<IChatCompletionService>(deepSeek);
    kernel = kernelBuilder.Build();
    translator = new SrtTranslator(kernel, deepSeek);
}

int success = 0, fail = 0;
foreach (var file in allSrt)
{
    string outFile;
    if (offsetOnly)
        outFile = Path.Combine(dir, Path.GetFileNameWithoutExtension(file) + ".offset.srt");
    else
        outFile = Path.Combine(dir, Path.GetFileNameWithoutExtension(file) + ".zh.srt");

    if (File.Exists(outFile))
    {
        Console.WriteLine($"跳过 (已存在): {Path.GetFileName(outFile)}");
        continue;
    }

    try
    {
        Console.WriteLine($"处理: {Path.GetFileName(file)} -> {Path.GetFileName(outFile)}");
        var bytes = await File.ReadAllBytesAsync(file);
        var enc = EncodingHelper.DetectEncoding(bytes);
        var srtText = enc.GetString(bytes);
        string output;
        if (offsetOnly)
        {
            var blocks = SrtParser.Parse(srtText);
            var pairs = blocks.Select(b => (b, b.OriginalText));
            output = SrtParser.Rebuild(pairs, offsetSeconds);
        }
        else
        {
            output = await translator!.TranslateAsync(srtText, offsetSeconds);
        }
        // Always write with UTF-8 BOM for compatibility with common players
        await File.WriteAllTextAsync(outFile, output, new System.Text.UTF8Encoding(true));
        success++;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"失败: {Path.GetFileName(file)} => {ex.Message}");
        fail++;
    }
}

Console.WriteLine($"完成。成功 {success}，失败 {fail}。");
Console.Read();
