using LogMyDay.Shared.DTOs;

namespace LogMyDay.Api.Application.Interfaces;

public interface IActivityService
{
    Task<ActivityResponse> GetById(int id, Guid userId);
    Task<List<ActivityResponse>> GetAll(Guid userId);
    Task<ActivityResponse> Create(ActivityRequest calendarRequest, Guid userId, bool isSkipMarker = false);
    Task<ActivityResponse> Update(int id, ActivityRequest request, Guid userId);
    /// <summary>Replaces the tag's entry on the local day of <c>request.DateStarted</c> (the
    /// earliest one when there are several) through <see cref="Update"/>, or creates one through
    /// <see cref="Create"/>. Used by reminder/todo <c>AutoLogMode.ResetIfExists</c>, so the
    /// write gets the same validation and event log as any other.</summary>
    Task<ActivityResponse> ReplaceForDay(ActivityRequest request, Guid userId);
    Task<bool> Delete(int id, Guid userId);
    Task<List<ActivityResponse>> GetByDate(ActivityRequest request, Guid userId);
    Task<PagedResult<ActivityResponse>> GetPaged(
        int pageNumber,
        int pageSize,
        string orderBy,
        Guid userId,
        int? tagId = null,
        DateTime? startDate = null,
        DateTime? endDate = null,
        string? descriptionFilter = null
    );
    Task<PagedResult<ActivityResponse>> GetPagedByWeeks(
        int weekPageNumber,
        int weeksPerPage,
        string orderBy,
        Guid userId,
        int? tagId = null,
        DateTime? startDate = null,
        DateTime? endDate = null,
        string? descriptionFilter = null
    );
    Task<PagedResult<ActivityResponse>> GetPagedByMonths(
        int monthPageNumber,
        int monthsPerPage,
        string orderBy,
        Guid userId,
        int? tagId = null,
        DateTime? startDate = null,
        DateTime? endDate = null,
        string? descriptionFilter = null
    );
    Task<List<ActivityResponse>> GetByYear(int year, Guid userId, int? tagId = null);
    Task<List<int>> GetAvailableYears(Guid userId, int? tagId = null);
    Task<bool> HasActivityForTimeGranularity(int tagId, DateTime dateStarted, Guid userId, int? excludeActivityId = null);

    /// <summary>The tag's activity in the period (per its time granularity) containing dateStarted:
    /// the earliest, the one a number accumulates on. Null for none, and for an Exact tag.</summary>
    Task<int?> FindActivityInPeriod(int tagId, DateTime dateStarted, Guid userId, int? excludeActivityId = null);
    Task<bool> HasActivityForTagOnDate(int tagId, DateOnly date, Guid userId);
    Task<PeriodSumResponse> GetPeriodSum(int tagId, DateTime dateStarted, Guid userId, int? excludeActivityId = null);
}
