namespace LogMyDay.Shared.DTOs;

public class DuplicateCheckResponse
{
    public bool HasDuplicate { get; set; }

    /// <summary>The tag's activity in the period, the earliest when there are several (the one a
    /// number accumulates on); null when there is none.</summary>
    public int? ExistingActivityId { get; set; }
}
