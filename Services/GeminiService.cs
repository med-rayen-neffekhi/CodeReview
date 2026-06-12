using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AICodeReviewerAgent.Models;
using Microsoft.Extensions.Logging;

namespace AICodeReviewerAgent.Services;

// GeminiService is the AI integration layer.
// It sends prompts to Gemini and falls back to Groq when Gemini is unavailable.
public class GeminiService : IGeminiService
{
    private const string GeminiEndpoint = "https://generativelanguage.googleapis.com/v1/models/gemini-2.5-flash:generateContent";
    private const string GroqEndpoint   = "https://api.groq.com/openai/v1/chat/completions";
    private const string GroqModel      = "llama-3.3-70b-versatile";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<GeminiService> _logger;
    private readonly string _geminiApiKey;
    private readonly string _groqApiKey;
    private readonly string _promptsDirectory;

    public GeminiService(IHttpClientFactory httpClientFactory, ILogger<GeminiService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger            = logger;

        _geminiApiKey = Environment.GetEnvironmentVariable("GEMINI_API_KEY") ?? string.Empty;
        _groqApiKey   = Environment.GetEnvironmentVariable("GROQ_API_KEY")   ?? string.Empty;
        
        // Set prompts directory — use the directory where the app is running
        _promptsDirectory = Path.Combine(AppContext.BaseDirectory, "Prompts");

        if (string.IsNullOrEmpty(_geminiApiKey))
            throw new InvalidOperationException("Environment variable 'GEMINI_API_KEY' is required.");
    }

    public async Task<string> GenerateReviewAsync(IReadOnlyList<PRFile> changedFiles, string owner, string repo, int pullRequestNumber)
    {
        var summary = new StringBuilder();
        summary.AppendLine($"Repository: {owner}/{repo}");
        summary.AppendLine($"Pull Request: #{pullRequestNumber}");
        summary.AppendLine();

        foreach (var file in changedFiles)
        {
            summary.AppendLine("---");
            summary.AppendLine($"File: {file.FileName}");
            summary.AppendLine($"Status: {file.Status}");
            summary.AppendLine($"Additions: {file.Additions}, Deletions: {file.Deletions}");
            summary.AppendLine("Patch:");
            summary.AppendLine(file.Patch);
            summary.AppendLine();
        }

        var promptText = await BuildReviewPrompt(summary.ToString());
        return await QueryWithFallbackAsync(promptText);
    }
    public async Task<string> GenerateReviewSummaryAsync(
    IReadOnlyList<ReviewComment> comments,
    IReadOnlyList<PRFile> files,
    int score)
{
    var context = new StringBuilder();
    context.AppendLine($"A pull request touching {files.Count} file(s) was reviewed.");
    context.AppendLine($"Files changed: {string.Join(", ", files.Select(f => f.FileName))}");
    context.AppendLine($"Total findings: {comments.Count}");
    context.AppendLine($"Score: {score}/100");
    context.AppendLine();
    context.AppendLine("Findings:");

    foreach (var comment in comments)
    {
        var firstLine = comment.Message
            .Split('\n')
            .FirstOrDefault(l => l.Trim().Length > 0) ?? "";
        context.AppendLine($"- {firstLine.Trim()} in {comment.FilePath} line {comment.Line}");
    }

    var summaryPromptTemplate = await LoadPromptAsync("SummaryPrompt.md");
    var prompt = new StringBuilder();
    prompt.AppendLine(summaryPromptTemplate);
    prompt.AppendLine();
    prompt.AppendLine(context.ToString());

    return await QueryWithFallbackAsync(prompt.ToString());
}

    public async Task<string> AnswerQuestionAsync(string owner, string repo, int pullRequestNumber, string developerQuestion, string codeContext)
    {
        var questionPromptTemplate = await LoadPromptAsync("QuestionPrompt.md");
        var prompt = new StringBuilder();
        prompt.AppendLine(questionPromptTemplate);
        prompt.AppendLine($"Repository: {owner}/{repo} | PR: #{pullRequestNumber}");
        prompt.AppendLine();
        prompt.AppendLine(codeContext);
        prompt.AppendLine("Developer question:");
        prompt.AppendLine(developerQuestion);

        return await QueryWithFallbackAsync(prompt.ToString());
    }

    // ── Routing ───────────────────────────────────────────────────────────────

    private async Task<string> QueryWithFallbackAsync(string promptText)
    {
        const int maxAttempts = 2;

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                return await CallGeminiAsync(promptText);
            }
            catch (HttpRequestException ex) when (
                ex.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable ||
                ex.StatusCode == System.Net.HttpStatusCode.TooManyRequests    ||
                ex.StatusCode == System.Net.HttpStatusCode.GatewayTimeout)
            {
                _logger.LogWarning(
                    "Gemini unavailable on attempt {Attempt}/{Max} ({StatusCode}). {Next}",
                    attempt, maxAttempts, ex.StatusCode,
                    attempt < maxAttempts ? "Retrying in 5s..." : "Switching to Groq.");

                if (attempt < maxAttempts)
                    await Task.Delay(5_000);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Gemini non-recoverable error. Aborting Gemini.");
                break;
            }
        }

        // Gemini failed — fall back to Groq
        _logger.LogWarning("Gemini failed. Falling back to Groq.");
        try
        {
            var result = await CallGroqAsync(promptText);
            _logger.LogInformation("Groq fallback succeeded.");
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Groq fallback also failed.");
            throw new InvalidOperationException("Both Gemini and Groq are unavailable. Please try again later.", ex);
        }
    }

    // ── Gemini ────────────────────────────────────────────────────────────────

    private async Task<string> CallGeminiAsync(string promptText)
    {
        var client = _httpClientFactory.CreateClient();

        using var request = new HttpRequestMessage(HttpMethod.Post, GeminiEndpoint);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Add("x-goog-api-key", _geminiApiKey);

        var payload = new
        {
            contents = new[]
            {
                new { parts = new[] { new { text = promptText } } }
            },
            generationConfig = new
            {
                temperature     = 0.0,
                maxOutputTokens = 8192,
                topP            = 0.95,
                topK            = 40
            }
        };

        var body = JsonSerializer.Serialize(payload);
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            var errorContent = await response.Content.ReadAsStringAsync();
            _logger.LogError("Gemini API error: {StatusCode} - {Error}", response.StatusCode, errorContent);
            response.EnsureSuccessStatusCode();
        }

        var content = await response.Content.ReadAsStringAsync();

        using var doc      = JsonDocument.Parse(content);
        var candidates     = doc.RootElement.GetProperty("candidates");
        if (candidates.GetArrayLength() == 0) return string.Empty;

        var firstCandidate = candidates[0];

        // Detect truncation — if finishReason is MAX_TOKENS the JSON will be incomplete
        if (firstCandidate.TryGetProperty("finishReason", out var finishReason) &&
            finishReason.GetString() == "MAX_TOKENS")
        {
            _logger.LogWarning("Gemini response was truncated (MAX_TOKENS). Falling back to Groq.");
            throw new HttpRequestException("Gemini response truncated.", null, System.Net.HttpStatusCode.ServiceUnavailable);
        }

        var parts = firstCandidate.GetProperty("content").GetProperty("parts");
        if (parts.GetArrayLength() == 0) return string.Empty;

        return parts[0].GetProperty("text").GetString() ?? string.Empty;
    }

    // ── Groq ──────────────────────────────────────────────────────────────────

    private async Task<string> CallGroqAsync(string promptText)
    {
        if (string.IsNullOrEmpty(_groqApiKey))
            throw new InvalidOperationException("Environment variable 'GROQ_API_KEY' is required for fallback.");

        var client  = _httpClientFactory.CreateClient();
        var payload = new
        {
            model       = GroqModel,
            temperature = 0.0,
            max_tokens  = 8192,
            messages    = new[] { new { role = "user", content = promptText } }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, GroqEndpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _groqApiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        _logger.LogInformation("Calling Groq ({Model})", GroqModel);

        using var response = await client.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync();
            _logger.LogError("Groq error: {StatusCode} — {Error}", response.StatusCode, error);
            response.EnsureSuccessStatusCode();
        }

        var content = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(content);

        return doc.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString() ?? string.Empty;
    }

    // ── Prompt ────────────────────────────────────────────────────────────────

    private async Task<string> LoadPromptAsync(string promptFileName)
    {
        var promptPath = Path.Combine(_promptsDirectory, promptFileName);
        
        if (!File.Exists(promptPath))
        {
            _logger.LogWarning("Prompt file not found at {PromptPath}", promptPath);
            throw new FileNotFoundException($"Prompt file not found: {promptPath}");
        }

        return await File.ReadAllTextAsync(promptPath);
    }

    private async Task<string> BuildReviewPrompt(string summary)
    {
        var template = await LoadPromptAsync("ReviewPrompt.md");
        template = template + "\n\nPR Diff:\n\n" + summary;
        return template;
    }
}