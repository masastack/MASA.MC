# Proposal

## Why

云MAS错误码到中文说明的翻译字典（`YunMasFailureReasonMapper`）目前在前后端各保留一份：后端一份在 `Masa.Mc.Infrastructure.Sms`（供失败详情 XLSX 导出使用），前端一份在管理端仓库 `masa.stack.mfe`（供消息记录列表、详情与失败原因概览页面展示使用，位于 `Masa.Mc.Web.Admin/Global`）。字典维护依赖两边手工同步，漂移已经发生：后端 2026-12 错误码维护刚新增约 27 个错误码，前端副本随即落后一版。根治方式是让后端成为唯一数据源：由服务端把云MAS失败原因翻译成管理端展示文本后随查询结果下发，前端删除自带字典。

同时，运营排查云MAS失败时需要向服务商报送原始错误码（例如携号转网既有文档中的 `M2:0057`，也有客服确认的 `M2:0157`），只展示中文说明会丢失这一信息，所以展示文本同时带上原始错误码。

## What Changes

- 消息记录列表与详情（`MessageRecordDto.FailureReason`）、渠道失败原因概览（`ChannelFailureReasonOverviewDto.FailureReason`）：云MAS短信渠道的 `FailureReason` 由服务端翻译为展示文本，**不新增任何字段**。
    - 命中错误码字典：`中文说明 [原始错误码]`，例如 `携号转网 [M2:0157]`。
    - 未命中字典：原始错误码，不追加方括号。
    - 非云MAS渠道与空值：与现状一致；概览中空原因的占位值 `Unknown` 不参与翻译。
- **BREAKING（值语义）**：云MAS短信渠道记录的 `FailureReason` 由“原始错误码”变为“展示文本”。字段名、类型、接口路径与响应结构均不变；只影响把该字段当作原始错误码使用的消费方。已查证的消费方只有管理端 `masa.stack.mfe`，随本变更同步改造。
- 筛选行为不变：`GetMessageRecordInputDto.FailureReason` 仍按数据库存储的原始值匹配，现在界面展示了原始错误码，可直接复制到筛选框。
- 失败详情导出不变：“错误码”列为原始错误码，“失败原因”列为中文说明。
- 管理端前端（`masa.stack.mfe`，另一仓库）：直接展示 `FailureReason`，删除自带的 `YunMasFailureReasonMapper` 及饼图的 `UseFailureReasonMapping` 参数。

## Capabilities

### New Capabilities

- `failure-reason-display`: 管理端失败原因展示能力。消息记录与渠道失败原因概览接口的 `FailureReason` 由服务端按统一的云MAS错误码字典翻译为「中文说明 [原始错误码]」，翻译数据源唯一，前端无需自带字典。

### Modified Capabilities

无。（`failure-details-xlsx-export` 由尚未 archive 的变更引入，本变化不改动其已有需求）

## Impact

- 影响 `Masa.Mc.Infrastructure.Sms`：`YunMasFailureReasonMapper.GetFailureReasonDisplay` 的返回格式增加原始错误码。该方法此前没有调用方；导出链路使用的 `TryGetDescription` 与字典内容不变。
- 影响 `Masa.Mc.Service`：`MessageRecordQueryHandler`（列表 `GetListAsync`、详情 `GetAsync`）与 `ChannelStatisticsQueryHandler`（失败原因概览）翻译 `FailureReason`；概览的空原因占位值提取为常量。
- 不涉及 Contracts 字段增删、数据库模型、PostgreSQL/SQL Server migration、Dapr、scheduler、消息发送/回执/退订行为。
- 跨仓库跟进：`masa.stack.mfe` 直接展示 `FailureReason` 并删除自带字典。发布顺序任意（见 design 的 Migration Plan）。
