using AICodeReviewerAgent.Models;
using Microsoft.Extensions.Logging;

namespace AICodeReviewerAgent.Services;

// CommentService is responsible for posting review comments and replies back to GitHub.
public class CommentService : ICommentService
{
    // Dependency: GitHub API service for making comment posts
    private readonly IGitHubService _gitHubService;
    
    // Dependency: Logger for recording operations and errors
    private readonly ILogger<CommentService> _logger;

    // Constructor: inject dependencies
    public CommentService(IGitHubService gitHubService, ILogger<CommentService> logger)
    {
        _gitHubService = gitHubService;
        _logger = logger;
    }

    // Posts each generated review comment to GitHub one by one
    public async Task PostCommentsAsync(string owner, string repo, int pullRequestNumber, IReadOnlyList<ReviewComment> comments)
    {
        // Iterate through each review comment from the AI analyzer
        foreach (var comment in comments)
        {
            // Log the action for debugging/auditing
            _logger.LogInformation("Posting review comment to {file} at line {line}", comment.FilePath, comment.Line);
            try
            {
                // Call GitHub API to post the comment on this specific file and line
                await _gitHubService.PostReviewCommentAsync(owner, repo, pullRequestNumber, comment);
            }
            catch (Exception ex)
            {
                // If posting fails, log but continue with remaining comments
                _logger.LogError(ex, "Failed to post review comment for {file}", comment.FilePath);
            }
        }
    }

    // Posts a reply to an existing issue or PR comment
    public async Task ReplyOnIssueCommentAsync(string owner, string repo, int issueNumber, string answer)
    {
        // Log that we're replying to the developer's mention
        _logger.LogInformation("Posting reply to issue comment on issue #{issueNumber}", issueNumber);
        
        // Call GitHub API to post the reply comment
        await _gitHubService.PostIssueCommentAsync(owner, repo, issueNumber, answer);
    }
}
