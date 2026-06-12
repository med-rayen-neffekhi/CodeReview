namespace AICodeReviewerAgent.Models;

// ReviewComment is the internal representation of a comment to post back to GitHub.
public class ReviewComment
{
    // Path to the file being commented on
    public string FilePath { get; set; } = string.Empty;
    
    // Line number in the file where the comment should be placed
    public int Line { get; set; }
    
    // The formatted comment message with title, summary, and suggested fix
    public string Message { get; set; } = string.Empty;
    
    // Side of the diff: "LEFT" (removed) or "RIGHT" (added). Defaults to "RIGHT"
    public string? Side { get; set; } = "RIGHT";
}
