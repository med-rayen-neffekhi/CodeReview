using AICodeReviewerAgent.Models;

namespace AICodeReviewerAgent.Services;

// Interface for comment posting services.
public interface ICommentService
{
    // Posts multiple review comments to a pull request
    Task PostCommentsAsync(string owner, string repo, int pullRequestNumber, IReadOnlyList<ReviewComment> comments);
    
    // Posts a reply comment to an existing issue or PR comment
    Task ReplyOnIssueCommentAsync(string owner, string repo, int issueNumber, string answer);
}
