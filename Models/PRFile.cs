namespace AICodeReviewerAgent.Models;

// PRFile represents a changed file in a pull request, including diff metadata.
public class PRFile
{
    // Full path to the file relative to repository root
    public string FileName { get; set; } = string.Empty;
    
    // The unified diff patch showing what changed in this file
    public string Patch { get; set; } = string.Empty;
    
    // Status of the file: "added", "removed", "modified", etc.
    public string Status { get; set; } = string.Empty;
    
    // Number of lines added in this file
    public int Additions { get; set; }
    
    // Number of lines deleted in this file
    public int Deletions { get; set; }
}
