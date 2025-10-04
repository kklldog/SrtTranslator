using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using SrtTranslater;

// 自动批量翻译当前目录下所有 .srt 文件，输出同名 .zh.srt

// 配置加载
IConfiguration configuration = new ConfigurationBuilder()
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
    .Build();

var apiKey = configuration["DeepSeek:ApiKey"] ?? Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY");
var model = configuration["DeepSeek:Model"] ?? "deepseek-chat";
var offsetStr = configuration["Subtitle:OffsetSeconds"] ?? Environment.GetEnvironmentVariable("OFFSET_SECONDS");
Console.Write("请输入时间偏移秒(可为负, 回车使用配置/默认0): ");
var inputOffset = Console.ReadLine();
if (!string.IsNullOrWhiteSpace(inputOffset)) offsetStr = inputOffset.Trim();
var offsetSeconds = double.TryParse(offsetStr, out var off) ? off : 0;
if (string.IsNullOrWhiteSpace(apiKey) || apiKey == "YOUR_KEY_HERE")
{
    Console.WriteLine("请在 appsettings.json 或环境变量中配置 DeepSeek API Key");
    return;
}

var dir = Directory.GetCurrentDirectory();
var allSrt = Directory.EnumerateFiles(dir, "*.srt", SearchOption.TopDirectoryOnly)
    .Where(p => !p.EndsWith(".zh.srt", StringComparison.OrdinalIgnoreCase) && !p.EndsWith(".translated.srt", StringComparison.OrdinalIgnoreCase))
    .OrderBy(p => p)
    .ToList();

if (allSrt.Count == 0)
{
    Console.WriteLine("当前目录没有待翻译的 .srt 文件");
    return;
}

Console.WriteLine($"发现 {allSrt.Count} 个 .srt 文件，开始翻译… 时间偏移: {offsetSeconds} 秒");

var kernelBuilder = Kernel.CreateBuilder();
var deepSeek = new DeepSeekChatCompletionService(apiKey, model);
kernelBuilder.Services.AddSingleton<IChatCompletionService>(deepSeek);
var kernel = kernelBuilder.Build();
var translator = new SrtTranslator(kernel, deepSeek);

int success = 0, fail = 0;
foreach (var file in allSrt)
{
    var outFile = Path.Combine(dir, Path.GetFileNameWithoutExtension(file) + ".zh.srt");
    if (File.Exists(outFile))
    {
        Console.WriteLine($"跳过 (已存在): {Path.GetFileName(outFile)}");
        continue;
    }
    try
    {
        Console.WriteLine($"翻译: {Path.GetFileName(file)} -> {Path.GetFileName(outFile)}");
        var srtText = await File.ReadAllTextAsync(file);
        var translated = await translator.TranslateAsync(srtText, offsetSeconds);
        await File.WriteAllTextAsync(outFile, translated);
        success++;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"失败: {Path.GetFileName(file)} => {ex.Message}");
        fail++;
    }
}

Console.WriteLine($"完成。成功 {success}，失败 {fail}。");
