namespace AICodeReviewerAgent.Models;

// DeveloperMessage holds parsed webhook data for comment-driven interactions.
public class DeveloperMessage
{
    // GitHub App installation ID for the repository where the comment was made
    public long InstallationId { get; set; }
    
    // Repository owner username
    public string Owner { get; set; } = string.Empty;
    
    // Repository name
    public string Repo { get; set; } = string.Empty;
    
    // Pull request number that the comment belongs to
    public int PullRequestNumber { get; set; }
    
    // The actual text content of the comment (what the developer wrote)
    public string CommentBody { get; set; } = string.Empty;
    
    // GitHub username of the person who made the comment
    public string Sender { get; set; } = string.Empty;
}
