using AICodeReviewerAgent.Models;

namespace AICodeReviewerAgent.Services;

// Interface for GitHub operations such as file reads, comments, and commits.
public interface IGitHubService
{
    // Gets a fresh access token for making API requests
    Task<string> GetInstallationTokenAsync();
    
    // Retrieves all files changed in a pull request with diffs
    Task<IReadOnlyList<PRFile>> GetPullRequestFilesAsync(string owner, string repo, int pullNumber);
    
    // Gets the commit SHA at the head of the pull request branch
    Task<string> GetPullRequestHeadShaAsync(string owner, string repo, int pullNumber);
    
    // Gets the branch name that the pull request is from
    Task<string> GetPullRequestBranchAsync(string owner, string repo, int pullNumber);
    
    // Fetches the full content of a file from a specific ref
    Task<(string content, string sha)> GetFileContentAndShaAsync(string owner, string repo, string path, string refSha);
    
    // Commits a modified file to a branch
    Task CommitFileAsync(string owner, string repo, string branch, string filePath, string newContent, string fileSha, string commitMessage);
    
    // Posts a review comment on a specific line of a file in a PR
    Task PostReviewCommentAsync(string owner, string repo, int pullNumber, ReviewComment comment);
    
    // Posts a general comment on a PR or issue
    Task PostIssueCommentAsync(string owner, string repo, int issueNumber, string body);
}