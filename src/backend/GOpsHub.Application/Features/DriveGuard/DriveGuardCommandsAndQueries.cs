using GOpsHub.Application.Common.CQRS;
using GOpsHub.Application.Common.Interfaces;
using GOpsHub.Application.Common.Models;
using GOpsHub.Domain.Entities;
using GOpsHub.Domain.Enums;
using GOpsHub.Domain.Interfaces;
using Hangfire;

namespace GOpsHub.Application.Features.DriveGuard;

public record AddMonitoredFolderCommand(string GoogleFolderId, string FolderName, string? FolderPath) : ICommand<MonitoredFolder>;

public class AddMonitoredFolderCommandHandler : ICommandHandler<AddMonitoredFolderCommand, MonitoredFolder>
{
    private readonly IRepository<MonitoredFolder> _folderRepo;

    public AddMonitoredFolderCommandHandler(IRepository<MonitoredFolder> folderRepo)
    {
        _folderRepo = folderRepo;
    }

    public async Task<MonitoredFolder> HandleAsync(AddMonitoredFolderCommand command, CancellationToken ct = default)
    {
        var folder = new MonitoredFolder
        {
            GoogleFolderId = command.GoogleFolderId,
            FolderName = command.FolderName,
            FolderPath = command.FolderPath,
            IsActive = true,
            AlertOnBulkDelete = true,
            BulkDeleteThreshold = 5
        };

        return await _folderRepo.CreateAsync(folder, ct);
    }
}

public record QuarantineFileCommand(string FileId, string QuarantineFolderId) : ICommand<bool>;

public class QuarantineFileCommandHandler : ICommandHandler<QuarantineFileCommand, bool>
{
    private readonly IDriveService _driveService;
    private readonly IRepository<SecurityAlert> _alertRepo;

    public QuarantineFileCommandHandler(IDriveService driveService, IRepository<SecurityAlert> alertRepo)
    {
        _driveService = driveService;
        _alertRepo = alertRepo;
    }

    public async Task<bool> HandleAsync(QuarantineFileCommand command, CancellationToken ct = default)
    {
        var targetFolderId = command.QuarantineFolderId;
        if (string.IsNullOrWhiteSpace(targetFolderId) || targetFolderId == "QUARANTINE_DEFAULT_FOLDER_ID")
        {
            targetFolderId = await _driveService.EnsureQuarantineFolderAsync(ct);
        }

        await _driveService.MoveFileAsync(command.FileId, targetFolderId, ct);

        var alert = await _alertRepo.FindOneAsync(a => a.FileId == command.FileId, ct);
        if (alert != null)
        {
            alert.IsResolved = true;
            alert.ResolvedAt = DateTime.UtcNow;
            alert.ResolutionNote = "File quarantined automatically to G-Ops Quarantine.";
            await _alertRepo.UpdateAsync(alert, ct);
        }

        return true;
    }
}

public record RestoreQuarantinedFileCommand(string FileId, string TargetFolderId) : ICommand<bool>;

public class RestoreQuarantinedFileCommandHandler : ICommandHandler<RestoreQuarantinedFileCommand, bool>
{
    private readonly IDriveService _driveService;
    private readonly IRepository<SecurityAlert> _alertRepo;

    public RestoreQuarantinedFileCommandHandler(IDriveService driveService, IRepository<SecurityAlert> alertRepo)
    {
        _driveService = driveService;
        _alertRepo = alertRepo;
    }

    public async Task<bool> HandleAsync(RestoreQuarantinedFileCommand command, CancellationToken ct = default)
    {
        await _driveService.RestoreFileAsync(command.FileId, command.TargetFolderId, ct);

        var alert = await _alertRepo.FindOneAsync(a => a.FileId == command.FileId, ct);
        if (alert != null)
        {
            alert.ResolutionNote = "File restored from quarantine by administrator.";
            await _alertRepo.UpdateAsync(alert, ct);
        }

        return true;
    }
}

public record GetMonitoredFoldersQuery() : IQuery<IReadOnlyList<MonitoredFolder>>;

public class GetMonitoredFoldersQueryHandler : IQueryHandler<GetMonitoredFoldersQuery, IReadOnlyList<MonitoredFolder>>
{
    private readonly IRepository<MonitoredFolder> _folderRepo;

    public GetMonitoredFoldersQueryHandler(IRepository<MonitoredFolder> folderRepo)
    {
        _folderRepo = folderRepo;
    }

    public async Task<IReadOnlyList<MonitoredFolder>> HandleAsync(GetMonitoredFoldersQuery query, CancellationToken ct = default)
    {
        return await _folderRepo.FindAsync(x => x.IsActive, ct);
    }
}

public record GetAuditLogsQuery(int Page = 1, int PageSize = 20) : IQuery<PagedResult<DriveAuditLog>>;

public class GetAuditLogsQueryHandler : IQueryHandler<GetAuditLogsQuery, PagedResult<DriveAuditLog>>
{
    private readonly IRepository<DriveAuditLog> _logRepo;

    public GetAuditLogsQueryHandler(IRepository<DriveAuditLog> logRepo)
    {
        _logRepo = logRepo;
    }

    public async Task<PagedResult<DriveAuditLog>> HandleAsync(GetAuditLogsQuery query, CancellationToken ct = default)
    {
        var (items, total) = await _logRepo.GetPagedAsync(
            null,
            query.Page,
            query.PageSize,
            x => x.ActionTimestamp,
            true,
            ct);

        return new PagedResult<DriveAuditLog>
        {
            Items = items,
            TotalCount = total,
            Page = query.Page,
            PageSize = query.PageSize
        };
    }
}

public record GetSecurityAlertsQuery(int Page = 1, int PageSize = 10) : IQuery<PagedResult<SecurityAlert>>;

public class GetSecurityAlertsQueryHandler : IQueryHandler<GetSecurityAlertsQuery, PagedResult<SecurityAlert>>
{
    private readonly IRepository<SecurityAlert> _alertRepo;

    public GetSecurityAlertsQueryHandler(IRepository<SecurityAlert> alertRepo)
    {
        _alertRepo = alertRepo;
    }

    public async Task<PagedResult<SecurityAlert>> HandleAsync(GetSecurityAlertsQuery query, CancellationToken ct = default)
    {
        var (items, total) = await _alertRepo.GetPagedAsync(
            x => !x.IsResolved,
            query.Page,
            query.PageSize,
            x => x.CreatedAt,
            true,
            ct);

        return new PagedResult<SecurityAlert>
        {
            Items = items,
            TotalCount = total,
            Page = query.Page,
            PageSize = query.PageSize
        };
    }
}

public record GetDriveGuardIntervalQuery() : IQuery<int>;

public class GetDriveGuardIntervalQueryHandler : IQueryHandler<GetDriveGuardIntervalQuery, int>
{
    private readonly IRepository<AppConfiguration> _configRepo;

    public GetDriveGuardIntervalQueryHandler(IRepository<AppConfiguration> configRepo)
    {
        _configRepo = configRepo;
    }

    public async Task<int> HandleAsync(GetDriveGuardIntervalQuery query, CancellationToken ct = default)
    {
        var config = await _configRepo.FindOneAsync(c => c.Key == "DriveGuardIntervalMinutes", ct)
            ?? await _configRepo.FindOneAsync(c => c.Key == "DriveGuardInterval", ct);
        if (config == null) return 120;
        return int.TryParse(config.Value, out int minutes) ? Math.Clamp(minutes, 1, 1440) : 120;
    }
}

public record UpdateDriveGuardIntervalCommand(int Minutes) : ICommand<int>;

public class UpdateDriveGuardIntervalCommandHandler : ICommandHandler<UpdateDriveGuardIntervalCommand, int>
{
    private readonly IRepository<AppConfiguration> _configRepo;
    private readonly Hangfire.IRecurringJobManager _recurringJobManager;

    public UpdateDriveGuardIntervalCommandHandler(
        IRepository<AppConfiguration> configRepo,
        Hangfire.IRecurringJobManager recurringJobManager)
    {
        _configRepo = configRepo;
        _recurringJobManager = recurringJobManager;
    }

    public async Task<int> HandleAsync(UpdateDriveGuardIntervalCommand command, CancellationToken ct = default)
    {
        var clamped = Math.Clamp(command.Minutes, 1, 1440);
        foreach (var key in new[] { "DriveGuardIntervalMinutes", "DriveGuardInterval" })
        {
            var config = await _configRepo.FindOneAsync(c => c.Key == key, ct);
            if (config == null)
            {
                await _configRepo.CreateAsync(new AppConfiguration { Key = key, Value = clamped.ToString() }, ct);
            }
            else
            {
                config.Value = clamped.ToString();
                config.UpdatedAt = DateTime.UtcNow;
                await _configRepo.UpdateAsync(config, ct);
            }
        }

        var cronExpr = GOpsHub.Application.Common.CronScheduleHelper.FromMinutes(clamped, defaultMinutes: 120);
        _recurringJobManager.AddOrUpdate<DriveGuardBackgroundJob>(
            "drive-guard-audit",
            job => job.RunAuditAsync(CancellationToken.None),
            cronExpr);

        return clamped;
    }
}

public record DeleteMonitoredFolderCommand(string FolderId) : ICommand<bool>;

public class DeleteMonitoredFolderCommandHandler : ICommandHandler<DeleteMonitoredFolderCommand, bool>
{
    private readonly IRepository<MonitoredFolder> _folderRepo;

    public DeleteMonitoredFolderCommandHandler(IRepository<MonitoredFolder> folderRepo)
    {
        _folderRepo = folderRepo;
    }

    public async Task<bool> HandleAsync(DeleteMonitoredFolderCommand command, CancellationToken ct = default)
    {
        await _folderRepo.DeleteAsync(command.FolderId, ct);
        return true;
    }
}

public record ResolveSecurityAlertCommand(string AlertId, string? Note = null) : ICommand<bool>;

public class ResolveSecurityAlertCommandHandler : ICommandHandler<ResolveSecurityAlertCommand, bool>
{
    private readonly IRepository<SecurityAlert> _alertRepo;

    public ResolveSecurityAlertCommandHandler(IRepository<SecurityAlert> alertRepo)
    {
        _alertRepo = alertRepo;
    }

    public async Task<bool> HandleAsync(ResolveSecurityAlertCommand command, CancellationToken ct = default)
    {
        var alert = await _alertRepo.GetByIdAsync(command.AlertId, ct);
        if (alert == null) return false;

        alert.IsResolved = true;
        alert.ResolvedAt = DateTime.UtcNow;
        alert.ResolutionNote = command.Note ?? "Đã xử lý bởi quản trị viên.";
        await _alertRepo.UpdateAsync(alert, ct);
        return true;
    }
}

public record GetFolderContentsQuery(string FolderId) : IQuery<IReadOnlyList<DriveFileInfo>>;

public class GetFolderContentsQueryHandler : IQueryHandler<GetFolderContentsQuery, IReadOnlyList<DriveFileInfo>>
{
    private readonly IDriveService _driveService;

    public GetFolderContentsQueryHandler(IDriveService driveService)
    {
        _driveService = driveService;
    }

    public async Task<IReadOnlyList<DriveFileInfo>> HandleAsync(GetFolderContentsQuery query, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query.FolderId))
            return Array.Empty<DriveFileInfo>();

        return await _driveService.ListFilesInFolderAsync(query.FolderId, ct);
    }
}
