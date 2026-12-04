// Copyright (c) MASA Stack All rights reserved.
// Licensed under the Apache License. See LICENSE.txt in the project root for license information.

namespace Masa.Mc.Service.Admin.Application.ChannelStatistics;

public class ChannelStatisticsQueryHandler
{
    /// <summary>
    /// 失败原因为空时的占位值，不是云MAS错误码，不参与错误码字典翻译。
    /// </summary>
    private const string UnknownFailureReason = "Unknown";

    private readonly IMcQueryContext _context;
    private readonly IDataFilter _dataFilter;
    private readonly IXlsxExporter _exporter;

    public ChannelStatisticsQueryHandler(IMcQueryContext context, IDataFilter dataFilter, IXlsxExporter exporter)
    {
        _context = context;
        _dataFilter = dataFilter;
        _exporter = exporter;
    }

    [EventHandler]
    public async Task GetAppVendorSendStatisticsAsync(GetAppVendorSendStatisticsQuery query)
    {
        using var dataFilter = _dataFilter.Disable<ISoftDelete>();
        var input = query.Input;
        var records = ApplyBaseFilter(_context.MessageRecordQueries.AsNoTracking(), input);
        records = ApplyAppChannelFilter(records);

        var receiverUsers = _context.MessageReceiverUserQueries.AsNoTracking();
        if (input.Vendor.HasValue)
        {
            var vendorPlatform = input.Vendor.Value.ToString();
            receiverUsers = receiverUsers.Where(x => x.Platform == vendorPlatform);
        }

        var grouped = await (from record in records
                             join receiver in receiverUsers
                                 on new { record.MessageTaskHistoryId, record.ChannelUserIdentity, record.UserId }
                                 equals new { receiver.MessageTaskHistoryId, receiver.ChannelUserIdentity, receiver.UserId } into receiverGroup
                             from receiver in receiverGroup.DefaultIfEmpty()
                             select new
                             {
                                 record.Success,
                                 Platform = receiver != null ? receiver.Platform : string.Empty
                             })
            .GroupBy(x => x.Platform)
            .Select(g => new VendorStat(
                g.Key,
                g.LongCount(),
                g.LongCount(x => x.Success == true),
                g.LongCount(x => x.Success == false),
                g.LongCount(x => x.Success == null)))
            .ToListAsync();

        var result = new List<AppVendorSendStatisticsDto>();
        foreach (var vendor in Enum.GetValues<AppVendor>())
        {
            var platform = vendor.ToString();
            var stat = grouped.FirstOrDefault(x => x.Platform == platform);
            result.Add(BuildVendorStatistics(vendor, vendor.ToString(), stat));
        }

        var unknownStats = grouped
            .Where(x => string.IsNullOrWhiteSpace(x.Platform) || !Enum.TryParse<AppVendor>(x.Platform, out _))
            .ToList();
        if (unknownStats.Count > 0)
        {
            var total = unknownStats.Sum(x => x.TotalCount);
            var success = unknownStats.Sum(x => x.SuccessCount);
            var fail = unknownStats.Sum(x => x.FailCount);
            var noReceipt = unknownStats.Sum(x => x.NoReceiptCount);
            result.Add(new AppVendorSendStatisticsDto
            {
                Vendor = null,
                VendorName = "Unknown",
                TotalCount = total,
                SuccessCount = success,
                FailCount = fail,
                NoReceiptCount = noReceipt,
                SuccessRate = CalculateSuccessRate(success, total)
            });
        }

        if (input.Vendor.HasValue)
        {
            result = result.Where(x => x.Vendor == input.Vendor).ToList();
        }

        query.Result = result;
    }

    [EventHandler]
    public async Task GetChannelSendStatisticsAsync(GetChannelSendStatisticsQuery query)
    {
        using var dataFilter = _dataFilter.Disable<ISoftDelete>();
        var input = query.Input;
        var records = ApplyBaseFilter(_context.MessageRecordQueries.AsNoTracking(), input);
        records = ApplyVendorFilter(records, input);

        var summary = await BuildSummaryAsync(records);
        query.Result = summary;
    }

    [EventHandler]
    public async Task GetChannelSendTrendAsync(GetChannelSendTrendQuery query)
    {
        using var dataFilter = _dataFilter.Disable<ISoftDelete>();
        var input = query.Input;
        var records = ApplyBaseFilter(_context.MessageRecordQueries.AsNoTracking(), input);
        records = ApplyVendorFilter(records, input);

        var result = await records
            .GroupBy(x => x.ExpectSendTime!.Value.AddHours(8).Date)
            .Select(g => new ChannelSendTrendDto
            {
                Date = g.Key,
                TotalCount = g.LongCount(),
                SuccessCount = g.LongCount(x => x.Success == true),
                FailCount = g.LongCount(x => x.Success == false),
                NoReceiptCount = g.LongCount(x => x.Success == null)
            })
            .OrderBy(x => x.Date)
            .ToListAsync();

        query.Result = result;
    }

    [EventHandler]
    public async Task GetChannelFailureReasonOverviewAsync(GetChannelFailureReasonOverviewQuery query)
    {
        using var dataFilter = _dataFilter.Disable<ISoftDelete>();
        var input = query.Input;
        var records = ApplyBaseFilter(_context.MessageRecordQueries.AsNoTracking(), input);
        records = ApplyVendorFilter(records, input);

        var rawGroups = await records
            .Where(x => x.Success == false)
            .Select(x => new
            {
                FailureReason = string.IsNullOrWhiteSpace(x.FailureReason) ? UnknownFailureReason : x.FailureReason.Trim(),
                IsAliyunSmsChannel = x.Channel.Type == ChannelTypes.Sms && x.Channel.Provider == (int)SmsProviders.Aliyun,
                IsYunMasSms = x.Channel.Type == ChannelTypes.Sms && x.Channel.Provider == (int)SmsProviders.YunMas
            })
            .GroupBy(x => new
            {
                x.FailureReason,
                x.IsAliyunSmsChannel,
                x.IsYunMasSms
            })
            .Select(g => new
            {
                g.Key.FailureReason,
                g.Key.IsAliyunSmsChannel,
                g.Key.IsYunMasSms,
                Count = g.LongCount()
            })
            .ToListAsync();

        var result = rawGroups
            .GroupBy(x => x.IsAliyunSmsChannel ? NormalizeFailureReason(x.FailureReason) : x.FailureReason)
            .Select(g => new ChannelFailureReasonOverviewDto
            {
                FailureReason = g.Key != UnknownFailureReason && g.Any(x => x.IsYunMasSms)
                    ? YunMasFailureReasonMapper.GetFailureReasonDisplay(g.Key, true)
                    : g.Key,
                Count = g.Sum(x => x.Count)
            })
            .OrderByDescending(x => x.Count)
            .ToList();

        query.Result = result;
    }

    [EventHandler]
    public async Task ExportChannelFailureReasonDetailsAsync(ExportChannelFailureReasonDetailsQuery query)
    {
        using var dataFilter = _dataFilter.Disable<ISoftDelete>();
        var input = query.Input;
        var records = ApplyBaseFilter(_context.MessageRecordQueries.AsNoTracking(), input);
        records = ApplyVendorFilter(records, input);

        var exportQuery = records
            .Where(x => x.Success == false)
            .OrderByDescending(x => x.SendTime ?? x.ExpectSendTime ?? DateTimeOffset.MinValue)
            .Select(x => new
            {
                x.DisplayName,
                x.ChannelUserIdentity,
                x.FailureReason,
                IsYunMasSms = x.Channel.Type == ChannelTypes.Sms && x.Channel.Provider == (int)SmsProviders.YunMas,
                x.ExpectSendTime,
                x.SendTime,
                x.MessageId
            });

        const int maxExportCount = 100000;
        var exportCount = await exportQuery.CountAsync();
        if (exportCount > maxExportCount)
        {
            throw new UserFriendlyException("导出数据量过大，请缩小筛选范围");
        }
        var exportRecords = await exportQuery.ToListAsync();
        var exportTimeZone = CultureTimeZoneResolver.GetDefaultCultureTimeZone();
        var exportItems = exportRecords.Select(x =>
        {
            var (errorCode, failureReason) = SplitFailureReason(x.FailureReason, x.IsYunMasSms);
            return new FailureReasonDetailExportItem
            {
                DisplayName = x.DisplayName,
                ChannelUserIdentity = x.ChannelUserIdentity,
                ErrorCode = errorCode,
                FailureReason = failureReason,
                ExpectSendTime = CultureTimeZoneResolver.ConvertTime(x.ExpectSendTime, exportTimeZone),
                SendTime = CultureTimeZoneResolver.ConvertTime(x.SendTime, exportTimeZone),
                MessageId = x.MessageId
            };
        }).ToList();

        query.Result = await _exporter.ExportAsByteArray(exportItems);
    }

    private static AppVendorSendStatisticsDto BuildVendorStatistics(AppVendor vendor, string vendorName, VendorStat? stat)
    {
        var total = stat?.TotalCount ?? 0L;
        var success = stat?.SuccessCount ?? 0L;
        var fail = stat?.FailCount ?? 0L;
        var noReceipt = stat?.NoReceiptCount ?? 0L;

        return new AppVendorSendStatisticsDto
        {
            Vendor = vendor,
            VendorName = vendorName,
            TotalCount = total,
            SuccessCount = success,
            FailCount = fail,
            NoReceiptCount = noReceipt,
            SuccessRate = CalculateSuccessRate(success, total)
        };
    }

    private static decimal CalculateSuccessRate(long successCount, long totalCount)
    {
        if (totalCount == 0)
        {
            return 0;
        }

        return Math.Round(successCount * 100m / totalCount, 2, MidpointRounding.AwayFromZero);
    }

    private IQueryable<MessageRecordQueryModel> ApplyBaseFilter(IQueryable<MessageRecordQueryModel> query, ChannelSendStatisticsInputDto input)
    {
        Expression<Func<MessageRecordQueryModel, bool>> condition = x => true;
        condition = condition.And(input.ChannelId.HasValue, x => x.ChannelId == input.ChannelId);
        condition = condition.And(input.TemplateId.HasValue, x => x.MessageEntityType == MessageEntityTypes.Template && x.MessageEntityId == input.TemplateId);
        condition = condition.And(true, x => x.ExpectSendTime >= input.StartTime);
        condition = condition.And(true, x => x.ExpectSendTime <= input.EndTime);
        return query.Where(condition);
    }

    private IQueryable<MessageRecordQueryModel> ApplyVendorFilter(IQueryable<MessageRecordQueryModel> records, ChannelSendStatisticsInputDto input)
    {
        if (!input.Vendor.HasValue)
        {
            return records;
        }

        records = ApplyAppChannelFilter(records);

        var platform = input.Vendor.Value.ToString();
        var receiverUsers = _context.MessageReceiverUserQueries.AsNoTracking()
            .Where(x => x.Platform == platform);

        return from record in records
               join receiver in receiverUsers
                   on new { record.MessageTaskHistoryId, record.ChannelUserIdentity, record.UserId }
                   equals new { receiver.MessageTaskHistoryId, receiver.ChannelUserIdentity, receiver.UserId }
               select record;
    }

    private IQueryable<MessageRecordQueryModel> ApplyAppChannelFilter(IQueryable<MessageRecordQueryModel> records)
    {
        var channels = _context.ChannelQueryQueries.AsNoTracking()
            .Where(x => x.Type == ChannelTypes.App);

        return from record in records
               join channel in channels on record.ChannelId equals channel.Id
               select record;
    }

    private static async Task<ChannelSendStatisticsDto> BuildSummaryAsync(IQueryable<MessageRecordQueryModel> records)
    {
        var summary = await records
            .GroupBy(_ => 1)
            .Select(g => new
            {
                TotalCount = g.LongCount(),
                SuccessCount = g.LongCount(x => x.Success == true),
                FailCount = g.LongCount(x => x.Success == false),
                NoReceiptCount = g.LongCount(x => x.Success == null)
            })
            .FirstOrDefaultAsync();

        if (summary == null)
        {
            return new ChannelSendStatisticsDto();
        }

        return new ChannelSendStatisticsDto
        {
            TotalCount = summary.TotalCount,
            SuccessCount = summary.SuccessCount,
            FailCount = summary.FailCount,
            NoReceiptCount = summary.NoReceiptCount,
            SuccessRate = CalculateSuccessRate(summary.SuccessCount, summary.TotalCount)
        };
    }

    private sealed record VendorStat(string Platform, long TotalCount, long SuccessCount, long FailCount, long NoReceiptCount);

    private static string NormalizeFailureReason(string failureReason)
    {
        if (string.IsNullOrWhiteSpace(failureReason))
        {
            return UnknownFailureReason;
        }

        var colonIndex = failureReason.LastIndexOf(':');
        if (colonIndex > 0)
        {
            return failureReason[..colonIndex].Trim();
        }

        return failureReason.Trim();
    }

    /// <summary>
    /// 拆分导出的错误码与失败原因。
    /// 云MAS渠道：错误码为原始错误码，失败原因为中文说明（未命中字典时回退为原始错误码）。
    /// 其他渠道：错误码为空，失败原因保持原始内容。
    /// </summary>
    private static (string ErrorCode, string FailureReason) SplitFailureReason(string? failureReason, bool isYunMasSms)
    {
        if (string.IsNullOrWhiteSpace(failureReason))
        {
            return (string.Empty, UnknownFailureReason);
        }

        if (!isYunMasSms)
        {
            return (string.Empty, failureReason);
        }

        var errorCode = failureReason.Trim();
        var description = YunMasFailureReasonMapper.TryGetDescription(errorCode, out var mapped)
            ? mapped
            : errorCode;

        return (errorCode, description);
    }

}
