using System.Text;
using System.Text.RegularExpressions;
using AICodeReviewerAgent.Models;
using Microsoft.Extensions.Logging;

namespace AICodeReviewerAgent.Services;

// InteractionService handles developer mentions of the agent in GitHub comments.
// It can answer questions and apply approved auto-fixes using comment metadata.
public class InteractionService : IInteractionService
{
    private readonly IGitHubService _gitHubService;
    private readonly IGeminiService _geminiService;
    private readonly ICommentService _commentService;
    private readonly ILogger<InteractionService> _logger;
    private readonly IHttpClientFactory _httpClientFactory;


    public InteractionService(
        IGitHubService gitHubService,
        IGeminiService geminiService,
        ICommentService commentService,
        IHttpClientFactory httpClientFactory,
        ILogger<InteractionService> logger)
    {
        _gitHubService  = gitHubService;
        _geminiService  = geminiService;
        _commentService = commentService;
        _httpClientFactory = httpClientFactory;
        _logger         = logger;
    }

public async Task HandleAgentReviewMentionAsync(
    string owner, string repo, int issueNumber, int pullRequestNumber, string body)
{
    // Route: @agentreview approve FIX-XXXXXXXX
    var approveMatch = Regex.Match(
        body,
        @"@agentreview\s+approved\s+FIX-([A-F0-9]{8})",
        RegexOptions.IgnoreCase);

    if (approveMatch.Success)
    {
        var fixId = approveMatch.Groups[1].Value.ToUpper();
        await HandleApprovalAsync(owner, repo, issueNumber, pullRequestNumber, fixId);
        return;
    }

    // Route: @agentreview <question>
    var questionMatch = Regex.Match(body, @"@agentreview\s+(.*)", RegexOptions.IgnoreCase | RegexOptions.Singleline);
    if (!questionMatch.Success) return;

    var developerQuestion = questionMatch.Groups[1].Value.Trim();
    if (string.IsNullOrWhiteSpace(developerQuestion))
    {
        await _commentService.ReplyOnIssueCommentAsync(owner, repo, issueNumber,
            "Please provide a question after mentionning the agent .");
        return;
    }

    _logger.LogInformation("Processing @agentreview question: {Question}", developerQuestion);

    var files = await _gitHubService.GetPullRequestFilesAsync(owner, repo, pullRequestNumber);
    if (!files.Any())
    {
        await _commentService.ReplyOnIssueCommentAsync(owner, repo, issueNumber,
            "I could not find any files in this pull request to answer your question.");
        return;
    }

    var headSha = await _gitHubService.GetPullRequestHeadShaAsync(owner, repo, pullRequestNumber);
    var context = new StringBuilder();
    context.AppendLine("The pull request contains ONLY these files:");
    context.AppendLine();

    foreach (var file in files)
    {
        context.AppendLine($"--- File: {file.FileName} ---");
        context.AppendLine($"Status: {file.Status} | +{file.Additions} -{file.Deletions}");
        context.AppendLine("Patch:");
        context.AppendLine(file.Patch);

        try
        {
            var (content, _) = await _gitHubService.GetFileContentAndShaAsync(
                owner, repo, file.FileName, headSha);

            if (!string.IsNullOrEmpty(content) && content.Length < 2000)
            {
                context.AppendLine("Full file content:");
                context.AppendLine(content);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to fetch content for {FileName}", file.FileName);
        }

        context.AppendLine();
    }

    var answer = await _geminiService.AnswerQuestionAsync(
        owner, repo, pullRequestNumber, developerQuestion, context.ToString());

   await _commentService.ReplyOnIssueCommentAsync(owner, repo, issueNumber,
    $"**🤖 Agent Review Answer:**\n\n{answer}");
}

private async Task HandleApprovalAsync(
    string owner, string repo, int issueNumber, int pullRequestNumber, string fixId)
{
    _logger.LogInformation("Approval received for FIX-{FixId} on PR #{Pr}", fixId, pullRequestNumber);

    // Find the exact agent comment that has this fix ID
    var agentComment = await FindAgentCommentByFixIdAsync(owner, repo, issueNumber, fixId);

    if (agentComment == null)
    {
        await _commentService.ReplyOnIssueCommentAsync(owner, repo, issueNumber,
            $"⚠️ I could not find a fix with ID `FIX-{fixId}` on this PR. Make sure you copied the ID correctly.");
        return;
    }

    var filePath = ExtractBetween(agentComment, "AGENT_FILE:", "\n")?.Trim();
    var oldCode  = ExtractBetween(agentComment, "AGENT_OLD_CODE_START\n", "\nAGENT_OLD_CODE_END");
    var newCode  = ExtractBetween(agentComment, "AGENT_NEW_CODE_START\n", "\nAGENT_NEW_CODE_END");

    if (string.IsNullOrWhiteSpace(filePath) ||
        string.IsNullOrWhiteSpace(oldCode)  ||
        string.IsNullOrWhiteSpace(newCode))
    {
        await _commentService.ReplyOnIssueCommentAsync(owner, repo, issueNumber,
            "⚠️ Could not extract fix data from the comment. Please apply the fix manually.");
        return;
    }

    var headSha = await _gitHubService.GetPullRequestHeadShaAsync(owner, repo, pullRequestNumber);
    string fileContent;
    string fileSha;

    try
    {
        (fileContent, fileSha) = await _gitHubService.GetFileContentAndShaAsync(
            owner, repo, filePath, headSha);
    }
    catch (Exception ex)
    {
        _logger.LogError(ex, "Failed to fetch {FilePath}", filePath);
        await _commentService.ReplyOnIssueCommentAsync(owner, repo, issueNumber,
            $"⚠️ I could not read `{filePath}` to apply the fix.");
        return;
    }

    if (!fileContent.Contains(oldCode))
    {
        await _commentService.ReplyOnIssueCommentAsync(owner, repo, issueNumber,
            $"⚠️ The code to replace was not found in `{filePath}` — the file may have changed since this comment was posted. Please apply the fix manually.");
        return;
    }

    var updatedContent = fileContent.Replace(oldCode, newCode);
    var branch         = await _gitHubService.GetPullRequestBranchAsync(owner, repo, pullRequestNumber);

    try
    {
        await _gitHubService.CommitFileAsync(
            owner, repo, branch, filePath, updatedContent, fileSha,
            $"fix: auto-fix FIX-{fixId} applied by agentreview [approved]");
    }
    catch (Exception ex)
    {
        _logger.LogError(ex, "Failed to commit fix to {Branch}", branch);
        await _commentService.ReplyOnIssueCommentAsync(owner, repo, issueNumber,
            $"⚠️ Fix was generated but commit failed. Please apply manually.");
        return;
    }

    await _commentService.ReplyOnIssueCommentAsync(owner, repo, issueNumber,
        $"✅ `FIX-{fixId}` applied and committed to `{branch}`.\n\n**File:** `{filePath}`");
}

private async Task<string?> FindAgentCommentByFixIdAsync(
    string owner, string repo, int issueNumber, string fixId)
{
    var token  = await _gitHubService.GetInstallationTokenAsync();
    var client = _httpClientFactory.CreateClient();

    var url = $"https://api.github.com/repos/{owner}/{repo}/issues/{issueNumber}/comments?per_page=100";

    using var request = new HttpRequestMessage(HttpMethod.Get, url);
    request.Headers.Add("Authorization", $"Bearer {token}");
    request.Headers.Add("User-Agent", "ai-code-reviewer-agent");
    request.Headers.Add("Accept", "application/vnd.github+json");
    request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

    using var response = await client.SendAsync(request);
    if (!response.IsSuccessStatusCode) return null;

    var json      = await response.Content.ReadAsStringAsync();
    using var doc = System.Text.Json.JsonDocument.Parse(json);

    foreach (var comment in doc.RootElement.EnumerateArray())
    {
        var body = comment.TryGetProperty("body", out var b) ? b.GetString() : null;
        if (body != null && body.Contains($"AGENT_FIX_ID:{fixId}"))
            return body;
    }

    return null;
}

private static string? ExtractBetween(string source, string start, string end)
{
    var startIdx = source.IndexOf(start, StringComparison.Ordinal);
    if (startIdx < 0) return null;
    startIdx += start.Length;

    var endIdx = source.IndexOf(end, startIdx, StringComparison.Ordinal);
    if (endIdx < 0) return null;

    return source[startIdx..endIdx];
}
}