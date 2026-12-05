using LogMyDay.Api.Application.Interfaces;
using LogMyDay.Api.Application.Services;
using LogMyDay.Domain.Enums;
using LogMyDay.Shared.DTOs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace LogMyDay.Api.Controllers;

[Route("api/[controller]")]
public class ActivitiesController : BaseApiController
{
    private readonly IActivityService _activityService;
    private readonly ILogger<ActivitiesController> _logger;
    private readonly IEventLogService _eventLogService;
    private readonly ITagCheckService _tagCheckService;
    private readonly ITagTriggerEngine _tagTriggerEngine;

    public ActivitiesController(
        IActivityService activityService, 
        ILogger<ActivitiesController> logger,
        IAuthService authService,
        IEventLogService eventLogService,
        ITagCheckService tagCheckService,
        ITagTriggerEngine tagTriggerEngine) : base(authService)
    {
        _activityService = activityService;
        _logger = logger;
        _eventLogService = eventLogService;
        _tagCheckService = tagCheckService;
        _tagTriggerEngine = tagTriggerEngine;
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(int id)
    {
        var userId = GetCurrentUserId();
        var calendar = await _activityService.GetById(id, userId);

        if (calendar == null)
        {
            return NotFound();
        }

        return Ok(calendar);
    }    
    
    [HttpGet]
    public async Task<IActionResult> GetPaged([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 20, [FromQuery] string orderBy = "desc", [FromQuery] int? tagId = null, [FromQuery] DateTime? startDate = null, [FromQuery] DateTime? endDate = null, [FromQuery] string? descriptionFilter = null)
    {
        var userId = GetCurrentUserId();
        var pagedResult = await _activityService.GetPaged(pageNumber, pageSize, orderBy, userId, tagId, startDate, endDate, descriptionFilter);
        
        return Ok(pagedResult);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] ActivityRequest calendarRequest)
    {
        try
        {
            var userId = GetCurrentUserId();
            var createdCalendar = await _activityService.Create(calendarRequest, userId);
            createdCalendar.Warnings = await _tagCheckService.WarningsAfterSave(userId, createdCalendar);
            createdCalendar.Reminders = _tagTriggerEngine.TakeCreated();

            return Ok(createdCalendar);
        }
        catch (TagDayLockedException ex)
        {
            await _eventLogService.Log(GetCurrentUserId(), EventLogLevel.Info,
                $"Activity rejected: tag {ex.TagId} locked for {ex.Date:yyyy-MM-dd}",
                $"TagId: {calendarRequest.PrimaryTagId}, Date: {calendarRequest.DateStarted:yyyy-MM-dd HH:mm}");

            return Conflict(new { code = "tag-day-locked", tagId = ex.TagId, date = ex.Date.ToString("yyyy-MM-dd") });
        }
        catch (TagComputedException ex)
        {
            return TagComputed(ex);
        }
        catch (TagInRecordException ex)
        {
            return TagInRecord(ex);
        }
        catch (InvalidOperationException ex)
        {
            await _eventLogService.Log(GetCurrentUserId(), EventLogLevel.Error,
                $"Activity creation failed: {ex.Message}",
                $"TagId: {calendarRequest.PrimaryTagId}, Date: {calendarRequest.DateStarted:yyyy-MM-dd HH:mm}, Description: {calendarRequest.Description}");

            return Conflict(ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            await _eventLogService.Log(GetCurrentUserId(), EventLogLevel.Error,
                $"Activity creation failed: {ex.Message}",
                $"TagId: {calendarRequest.PrimaryTagId}, Date: {calendarRequest.DateStarted:yyyy-MM-dd HH:mm}");

            return NotFound(ex.Message);
        }
        catch (ArgumentException ex)
        {
            await _eventLogService.Log(GetCurrentUserId(), EventLogLevel.Error,
                $"Activity creation failed: {ex.Message}",
                $"TagId: {calendarRequest.PrimaryTagId}, Date: {calendarRequest.DateStarted:yyyy-MM-dd HH:mm}, Description: {calendarRequest.Description}");

            return BadRequest(ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error creating activity for tag {TagId}", calendarRequest.PrimaryTagId);
            await _eventLogService.Log(GetCurrentUserId(), EventLogLevel.Error,
                $"Activity creation failed for tag {calendarRequest.PrimaryTagId}",
                $"{ex.Message}\nTagId: {calendarRequest.PrimaryTagId}, Date: {calendarRequest.DateStarted:yyyy-MM-dd HH:mm}, Description: {calendarRequest.Description}");

            return StatusCode(500, "An internal error occurred while saving the activity.");
        }
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(int id, [FromBody] ActivityRequest request)
    {
        try
        {
            var userId = GetCurrentUserId();
            var updatedActivity = await _activityService.Update(id, request, userId);
            updatedActivity.Warnings = await _tagCheckService.WarningsAfterSave(userId, updatedActivity);
            updatedActivity.Reminders = _tagTriggerEngine.TakeCreated();

            return Ok(updatedActivity);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
        catch (TagComputedException ex)
        {
            return TagComputed(ex);
        }
        catch (TagInRecordException ex)
        {
            return TagInRecord(ex);
        }
        catch (InvalidOperationException ex)
        {
            await _eventLogService.Log(GetCurrentUserId(), EventLogLevel.Error,
                $"Activity update failed: {ex.Message}",
                $"ActivityId: {id}, TagId: {request.PrimaryTagId}, Date: {request.DateStarted:yyyy-MM-dd HH:mm}, Description: {request.Description}");

            return Conflict(ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(int id)
    {
        var userId = GetCurrentUserId();
        bool result;
        try
        {
            result = await _activityService.Delete(id, userId);
        }
        catch (TagComputedException ex)
        {
            return TagComputed(ex);
        }
        catch (TagInRecordException ex)
        {
            return TagInRecord(ex);
        }

        if (!result)
        {
            return NotFound();
        }

        return NoContent();
    }

    // Rows a Tag Activity Relations rule generates are read-only; the client explains that the
    // rule has to change instead.
    private ConflictObjectResult TagComputed(TagComputedException ex)
    {
        return Conflict(new { code = "tag-computed", tagId = ex.TagId, message = ex.Message });
    }

    // A record type's field is logged together with the other fields, as a record.
    private ConflictObjectResult TagInRecord(TagInRecordException ex)
    {
        return Conflict(new { code = "tag-in-record", tagId = ex.TagId, message = ex.Message });
    }

    [HttpPost("by-date")]
    public async Task<IActionResult> GetByDate([FromBody] ActivityRequest request)
    {
        var userId = GetCurrentUserId();
        
        return Ok(await _activityService.GetByDate(request, userId));
    }    
    
    [HttpGet("paged-by-weeks")]
    public async Task<IActionResult> GetPagedByWeeks([FromQuery] int weekPageNumber = 1, [FromQuery] int weeksPerPage = 12, [FromQuery] string orderBy = "desc", [FromQuery] int? tagId = null, [FromQuery] DateTime? startDate = null, [FromQuery] DateTime? endDate = null, [FromQuery] string? descriptionFilter = null)
    {
        var userId = GetCurrentUserId();
        var pagedResult = await _activityService.GetPagedByWeeks(weekPageNumber, weeksPerPage, orderBy, userId, tagId, startDate, endDate, descriptionFilter);
        return Ok(pagedResult);
    }

    [HttpGet("paged-by-months")]
    public async Task<IActionResult> GetPagedByMonths([FromQuery] int monthPageNumber = 1, [FromQuery] int monthsPerPage = 12, [FromQuery] string orderBy = "desc", [FromQuery] int? tagId = null, [FromQuery] DateTime? startDate = null, [FromQuery] DateTime? endDate = null, [FromQuery] string? descriptionFilter = null)
    {
        var userId = GetCurrentUserId();
        var pagedResult = await _activityService.GetPagedByMonths(monthPageNumber, monthsPerPage, orderBy, userId, tagId, startDate, endDate, descriptionFilter);
        return Ok(pagedResult);
    }    [HttpGet("by-year")]
    public async Task<IActionResult> GetByYear([FromQuery] int year, [FromQuery] int? tagId = null)
    {
        var userId = GetCurrentUserId();
        var activities = await _activityService.GetByYear(year, userId, tagId);
        return Ok(activities);
    }

    [HttpGet("available-years")]
    public async Task<IActionResult> GetAvailableYears([FromQuery] int? tagId = null)
    {
        var userId = GetCurrentUserId();
        var years = await _activityService.GetAvailableYears(userId, tagId);
        return Ok(years);
    }

    [HttpGet("check-duplicate")]
    public async Task<IActionResult> CheckDuplicate(
        [FromQuery] int tagId,
        [FromQuery] DateTime dateStarted,
        [FromQuery] int? activityId = null)
    {
        var userId = GetCurrentUserId();
        var existingActivityId = await _activityService.FindActivityInPeriod(tagId, dateStarted, userId, activityId);

        return Ok(new DuplicateCheckResponse
        {
            HasDuplicate = existingActivityId.HasValue,
            ExistingActivityId = existingActivityId
        });
    }

    [HttpGet("period-sum")]
    public async Task<IActionResult> GetPeriodSum(
        [FromQuery] int tagId,
        [FromQuery] DateTime dateStarted,
        [FromQuery] int? activityId = null)
    {
        try
        {
            var userId = GetCurrentUserId();
            var result = await _activityService.GetPeriodSum(tagId, dateStarted, userId, activityId);

            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
    }

    [HttpGet("has-activity-for-tag")]
    public async Task<IActionResult> HasActivityForTag([FromQuery] int tagId, [FromQuery] DateOnly date)
    {
        var userId = GetCurrentUserId();
        var result = await _activityService.HasActivityForTagOnDate(tagId, date, userId);

        return Ok(result);
    }
}