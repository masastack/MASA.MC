# Tasks

## 1. 翻译格式（Infrastructure）

- [x] 1.1 `YunMasFailureReasonMapper.GetFailureReasonDisplay`：云MAS渠道命中字典返回 `中文说明 [原始错误码]`，未命中返回原始错误码，非云MAS渠道返回原始值，空值返回空字符串；`TryGetDescription` 与字典内容不变

## 2. 消息记录查询（Service）

- [x] 2.1 `MessageRecordQueryHandler.GetListAsync`：`Adapt` 之后按 `dto.Channel.Type == ChannelTypes.Sms && dto.Channel.Provider == (int)SmsProviders.YunMas` 判定云MAS短信渠道，逐条翻译 `FailureReason`
- [x] 2.2 `MessageRecordQueryHandler.GetAsync`（详情）同样翻译；确认 Contracts 无字段增删

## 3. 失败原因概览（Service）

- [x] 3.1 `ChannelStatisticsQueryHandler.GetChannelFailureReasonOverviewAsync`：投影与分组键增加 `IsYunMasSms`，分组后仅对含云MAS记录的组翻译；分组粒度、计数与排序保持不变
- [x] 3.2 空原因占位值提取为常量 `UnknownFailureReason`（投影、`NormalizeFailureReason`、`SplitFailureReason` 共用），概览翻译时排除该占位值

## 4. 验证与交付

- [x] 4.1 编译受影响项目 `Masa.Mc.Infrastructure.Sms`、`Masa.Mc.Service`，`dotnet build` 0 错误，改动文件无新增警告
- [x] 4.2 映射器行为验证：命中字典（`M2:0157`、`M2:0057`、`100`、`CM:0142`）、描述自带括号（`MM:9999`）、键含空格（`DB: back`）、大小写与空白、未命中回退、非云MAS原样、空值，以及导出使用的 `TryGetDescription` 行为不变
- [x] 4.3 执行 `openspec validate translate-failure-reason-server-side --strict` 通过
- [x] 4.4 确认无 PostgreSQL / SQL Server migration 需要（无持久化模型改动，投影新增的 `IsYunMasSms` 与现有 `IsAliyunSmsChannel` 写法一致）
- [ ] 4.5 在带数据库的环境调用消息记录列表、详情与失败原因概览接口联调：云MAS命中与未命中、非云MAS渠道、空原因、用展示文本中的原始错误码筛选；两个数据库提供程序（PostgreSQL / SQL Server）各确认一次概览查询

## 5. 跨仓库跟进（masa.stack.mfe，另一仓库）

- [x] 5.1 消息记录列表与详情页面直接展示 `FailureReason`；失败原因概览页面与饼图直接使用接口返回的 `FailureReason`，移除 `UseFailureReasonMapping` 参数
- [x] 5.2 删除 `Masa.Mc.Web.Admin/Global/YunMasFailureReasonMapper.cs`，`dotnet build` 0 错误
