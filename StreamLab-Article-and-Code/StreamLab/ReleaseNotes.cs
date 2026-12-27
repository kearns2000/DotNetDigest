using System.Text;

// Generate a deterministic test response before measuring. No external API or repository.
internal static class ReleaseNotes
{
    public static string Create(int length)
    {
        string[] components =
        [
            "Build history", "Test explorer", "Deployment log", "Release calendar",
            "Pipeline dashboard", "Change review", "Run comparison", "Project activity"
        ];
        string[] changes =
        [
            "The branch selector remembers your last choice when you return from a pull request. Select All branches to clear a saved filter.",
            "You can open a comparison with the last successful run directly from a failed job. Both runs now show the commit that triggered them.",
            "A rerun keeps the original build number in the activity feed. Each attempt has its own link so you can share a particular failure.",
            "The CSV export now follows the visible date range and sort order. Timestamps use UTC so that teams can compare results across regions.",
            "When a job is cancelled, the status changes immediately and the details panel keeps the last completed step available for inspection.",
            "Keyboard navigation returns to the selected row when you close the details panel. Press Enter to open the same run again.",
            "A slow connection no longer clears the current results while a refresh is pending. A message shows when the data was last updated.",
            "A new filter hides successful jobs that have no warnings. Clear the filter to include them again in the list and the summary."
        ];

        var text = new StringBuilder("# Release notes for the build dashboard\n");
        int pullRequest = 4810;
        foreach (string component in components)
        {
            text.Append("\n## ").Append(component).Append("\n\n");
            foreach (string change in changes)
                text.Append("- ").Append(change).Append(" (PR #")
                    .Append(pullRequest++).Append(")\n");
        }
        if (text.Length < length) throw new ArgumentOutOfRangeException(nameof(length));
        return text.ToString(0, length);
    }
}
