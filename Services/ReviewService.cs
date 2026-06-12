using System.Text;
using System.Text.Json;
using AICodeReviewerAgent.Models;
using Microsoft.Extensions.Logging;

namespace AICodeReviewerAgent.Services;

// ReviewService orchestrates the pull request review process.
// It gathers changed files, sends them to AI, parses the response, and posts a summary comment.
public class ReviewService : IReviewService
{
    private readonly IGitHubService _gitHubService;
    private readonly IGeminiService _geminiService;
    private readonly ILogger<ReviewService> _logger;

    public ReviewService(IGitHubService gitHubService, IGeminiService geminiService, ILogger<ReviewService> logger)
    {
        _gitHubService = gitHubService;
        _geminiService = geminiService;
        _logger = logger;
    }

   public async Task<IReadOnlyList<ReviewComment>> AnalyzePullRequestAsync(string owner, string repo, int pullRequestNumber)
{
    var files = await _gitHubService.GetPullRequestFilesAsync(owner, repo, pullRequestNumber);
    if (!files.Any())
        return Array.Empty<ReviewComment>();

    foreach (var file in files)
    {
        _logger.LogInformation(
            "PR file: {FileName} | Status: {Status} | +{Add} -{Del} | PatchLength: {PatchLen}",
            file.FileName, file.Status, file.Additions, file.Deletions, file.Patch?.Length ?? 0);
    }

    var aiResponse = await _geminiService.GenerateReviewAsync(files, owner, repo, pullRequestNumber);
    _logger.LogInformation("Gemini raw response: {Response}", aiResponse);

    var comments = ParseGeminiResponse(aiResponse, files);

    if (!comments.Any())
    {
        _logger.LogWarning("No comments parsed from Gemini response — falling back to single summary comment");
        comments.Add(new ReviewComment
        {
            FilePath = files[0].FileName,
            Line     = 1,
            Message  = "⚠️ The AI reviewer could not produce structured findings for this PR. Please review manually.",
            Side     = "RIGHT"
        });
    }

    // Calculate score
    var score = CalculateScore(comments);
    _logger.LogInformation("PR score: {Score}/100", score);

    // Generate summary text via LLM
    var summaryText = await _geminiService.GenerateReviewSummaryAsync(comments, files, score);

    // Build and post summary as the very first comment
    var summaryComment = BuildSummaryComment(comments, files, score, summaryText);
    await _gitHubService.PostIssueCommentAsync(owner, repo, pullRequestNumber, summaryComment);

    return comments;
}

   private List<ReviewComment> ParseGeminiResponse(string aiResponse, IReadOnlyList<PRFile> files)
{
    var comments = new List<ReviewComment>();
    try
    {
        var clean = aiResponse
            .Replace("```json", "")
            .Replace("```", "")
            .Trim();

        using var doc = JsonDocument.Parse(clean);
        var findings  = doc.RootElement.GetProperty("findings");

        foreach (var finding in findings.EnumerateArray())
        {
            var filePath = finding.GetProperty("file").GetString() ?? files[0].FileName;
            var line     = finding.TryGetProperty("line", out var l)   ? l.GetInt32()   : 1;
            var severity = finding.TryGetProperty("severity", out var s) ? s.GetString() : "info";
            var type     = finding.TryGetProperty("type", out var t)   ? t.GetString()  : "info";
            var title    = finding.TryGetProperty("title", out var ti) ? ti.GetString() : "Review finding";
            var summary  = finding.TryGetProperty("summary", out var su) ? su.GetString() : "";
            var oldCode  = finding.TryGetProperty("old_code", out var oc) ? oc.GetString() : "";
            var newCode  = finding.TryGetProperty("new_code", out var nc) ? nc.GetString() : "";

            var severityIcon = severity?.ToLower() switch
            {
                "critical" => "🔴",
                "warning"  => "🟡",
                "info"     => "🔵",
                _          => "⚪"
            };

            var typeIcon = type?.ToLower() switch
            {
                "security"      => "🔒",
                "performance"   => "⚡",
                "bug"           => "🐛",
                "code-smell"    => "🧹",
                "best-practice" => "📋",
                _               => "💡"
            };

            var hasFix = !string.IsNullOrWhiteSpace(oldCode) && !string.IsNullOrWhiteSpace(newCode);
            var fixId  = hasFix ? Guid.NewGuid().ToString("N")[..8].ToUpper() : null;

            var message = new StringBuilder();

            // ── Visible section ──────────────────────────────────────────
            message.AppendLine($"{severityIcon}{typeIcon} **{title}**");
            message.AppendLine();
            message.AppendLine(summary);

            if (hasFix)
            {
                message.AppendLine();
                message.AppendLine("**Suggested fix:**");
                message.AppendLine("```diff");
                foreach (var codeLine in oldCode!.Split('\n'))
                    message.AppendLine($"- {codeLine}");
                foreach (var codeLine in newCode!.Split('\n'))
                    message.AppendLine($"+ {codeLine}");
                message.AppendLine("```");
                message.AppendLine();
                message.AppendLine($"✅ To apply this fix reply with mentionning the agent + approved FIX-{fixId}`");
            }

            message.AppendLine();
            message.AppendLine("*💬 Mention the agent + question if you need an explanation.*");

            // ── Machine-readable section (invisible to developers) ───────
            if (hasFix)
            {
                message.AppendLine();
                message.AppendLine("<!--");
                message.AppendLine($"AGENT_FIX_ID:{fixId}");
                message.AppendLine($"AGENT_FILE:{filePath}");
                message.AppendLine($"AGENT_LINE:{line}");
                message.AppendLine("AGENT_OLD_CODE_START");
                message.AppendLine(oldCode);
                message.AppendLine("AGENT_OLD_CODE_END");
                message.AppendLine("AGENT_NEW_CODE_START");
                message.AppendLine(newCode);
                message.AppendLine("AGENT_NEW_CODE_END");
                message.AppendLine("-->");
            }

            comments.Add(new ReviewComment
            {
                FilePath = filePath,
                Line     = Math.Max(1, line),
                Message  = message.ToString(),
                Side     = "RIGHT"
            });
        }
    }
    catch (Exception ex)
    {
        _logger.LogError(ex, "Failed to parse Gemini JSON response");
    }

    return comments;
}
private static int CalculateScore(IReadOnlyList<ReviewComment> comments)
{
    var score = 100;

    foreach (var comment in comments)
    {
        if (comment.Message.Contains("🔴"))      score -= 15;
        else if (comment.Message.Contains("🟡")) score -= 5;
        else if (comment.Message.Contains("🔵")) score -= 1;
    }

    return Math.Max(0, score);
}

private static string BuildSummaryComment(
    IReadOnlyList<ReviewComment> comments,
    IReadOnlyList<PRFile> files,
    int score,
    string summaryText)
{
    var criticalCount = comments.Count(c => c.Message.Contains("🔴"));
    var warningCount  = comments.Count(c => c.Message.Contains("🟡"));
    var infoCount     = comments.Count(c => c.Message.Contains("🔵"));

    var scoreEmoji = score switch
    {
        >= 90 => "🟢",
        >= 70 => "🟡",
        >= 50 => "🟠",
        _     => "🔴"
    };

    var sb = new StringBuilder();

    sb.AppendLine("## 🤖 AI Code Review Summary");
    sb.AppendLine();

    sb.AppendLine($"### {scoreEmoji} Score: {score}/100");
    sb.AppendLine();

    sb.AppendLine("### 📋 Overall Assessment");
    sb.AppendLine(summaryText);
    sb.AppendLine();

    sb.AppendLine("### 📊 Findings Breakdown");
    sb.AppendLine("| Severity | Count |");
    sb.AppendLine("|----------|-------|");
    sb.AppendLine($"| 🔴 Critical | {criticalCount} |");
    sb.AppendLine($"| 🟡 Warning  | {warningCount} |");
    sb.AppendLine($"| 🔵 Info     | {infoCount} |");
    sb.AppendLine($"| **Total**   | **{comments.Count}** |");
    sb.AppendLine();

    sb.AppendLine("### 📁 Files Reviewed");
    foreach (var file in files)
    {
        var fileFindings = comments.Count(c => c.FilePath == file.FileName);
        sb.AppendLine($"- `{file.FileName}` — +{file.Additions} -{file.Deletions} lines | {fileFindings} finding(s)");
    }

    sb.AppendLine();
    sb.AppendLine("---");
    sb.AppendLine("*Score: 🟢 90-100 Excellent | 🟡 70-89 Good | 🟠 50-69 Needs work | 🔴 0-49 Critical issues*");

    return sb.ToString();
}
}