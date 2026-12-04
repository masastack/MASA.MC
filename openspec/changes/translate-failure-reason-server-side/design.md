# Design

## Context

管理端两个展示面当前只下发存储的原始 `FailureReason`：`MessageRecordQueryHandler.GetListAsync` / `GetAsync` 通过 Mapster `Adapt` 从实体映射（查询均已 `Include(x => x.Channel)`）；`ChannelStatisticsQueryHandler.GetChannelFailureReasonOverviewAsync` 按原始值分组（阿里云短信另做 `NormalizeFailureReason` 归一）。中文翻译此前由前端 `masa.stack.mfe` 自带字典与后端失败详情导出链路各自完成，形成双份数据源。

`MessageRecord.FailureReason` 是各发送与回执环节随手写入的“杂烩”列：i18n 中文提示（每日上限、退订拦截）、`ex.Message`、厂商 `ErrMsg`、硬编码英文（`Invalid platform`、`invaliduser`）、`Recall message`，以及云MAS回执写入的原始错误码。只有云MAS回执行存的是错误码，其余渠道存的本来就是可读文本。

可直接复用的既有设施：

- 云MAS渠道判定模式：`Channel.Type == ChannelTypes.Sms && Channel.Provider == (int)SmsProviders.YunMas`（导出投影 `IsYunMasSms` 与概览投影 `IsAliyunSmsChannel` 同款写法，可翻译为 SQL）。
- 翻译器：`Masa.Mc.Infrastructure.Sms/YunMas/YunMasFailureReasonMapper`。`GetFailureReasonDisplay(reason, useFailureReasonMapping)` 在本变更前没有任何调用方，语义正好对应“管理端展示文本”；导出链路使用的是 `TryGetDescription`，两者互不影响。

## Goals / Non-Goals

**Goals:**

- 后端成为云MAS错误码翻译的唯一数据源；消息记录列表、详情、失败原因概览、失败详情导出四处使用同一字典。
- 不新增字段；展示文本同时包含中文说明与原始错误码。
- 已存在的历史记录无需迁移，字典维护立即对其生效。

**Non-Goals:**

- 不修改 `MessageRecord.FailureReason` 的存储内容、回执写入逻辑与筛选行为。
- 不支持按中文说明反查错误码进行筛选（筛选仍按存储的原始值匹配）。
- 不为阿里云短信等非云MAS渠道新增错误码解析；概览的阿里云归一逻辑保持现状。
- 不提供错误码字典查询接口。

## Decisions

### 1. 原地翻译 `FailureReason`，不新增字段

云MAS行的 `FailureReason` 直接返回展示文本。否决的备选：

- 新增 `FailureReasonDescription`：对所有非云MAS记录都是 `FailureReason` 的逐字复制，响应变大且前端要写回退逻辑；并且与导出里“错误码 + 失败原因”的命名口径不一致。
- 新增 `ErrorCode`（原始码）并把 `FailureReason` 改成中文说明：口径与导出一致，但仍多一个字段；单字段展示「中文说明 [原始错误码]」已满足“原始码可见”的诉求，暂无程序化读取原始码的需求。

保留原始值契约的唯一依据是“可能有未知外部消费方”，已逐项查证：筛选条件是请求参数，在数据库列上匹配，不读响应字段；失败详情导出直接读库，不经过这两个 DTO；`Masa.Mc.ApiGateways.Caller` 只透传 DTO；`MASA.Stack.Sdks` 无任何引用；管理端 mfe 删除字典后只做展示。因此风险仅限于未扫描到的其他仓库（见 Risks）。

### 2. 展示格式：`中文说明 [原始错误码]`

原始码放在说明之后并使用半角方括号：字典中有 98 条说明自带全角括号，若再用括号包原始码会出现 `（…）（…）` 相邻。方括号内保留存储值（去除首尾空白，不改大小写），方便复制到筛选框或向服务商报障。未命中字典时只返回原始码，不拼接，避免 `X [X]`。格式集中在 `YunMasFailureReasonMapper.GetFailureReasonDisplay` 一处，将来调整展示样式只改这里。

### 3. 读取时翻译，不改存储

翻译发生在查询处理阶段，数据库中的 `FailureReason` 仍是原始值：历史记录立即享受字典维护，筛选与导出继续依赖原始值。备选是写入时翻译——否决：历史数据不会更新，字典订正无法回溯。

### 4. 消息记录列表/详情：`Adapt` 之后按记录渠道逐条处理

`GetListAsync` 已 `Include(x => x.Channel)`，`Adapt` 后 `dto.Channel.Type` / `dto.Channel.Provider` 可用，逐条以 `isYunMasSms` 调用 `GetFailureReasonDisplay`；`GetAsync` 详情同样处理。Mapster Register 的 `MapToConstructor(true)` 配置不改。备选是在 Mapster 配置里做映射——否决：翻译依赖渠道判定与字典查询，属于应用层职责。

### 5. 失败原因概览：分组之后翻译，空原因占位值不翻译

投影增加 `IsYunMasSms`（与 `IsAliyunSmsChannel` 同模式）并纳入分组键，分组粒度仍按原始值，所以各分组的计数与排序与改动前一致；翻译只发生在最终组装 DTO 时，含云MAS记录的组才翻译，避免非云MAS渠道碰巧产生与云MAS错误码相同的字符串时被误翻译。由于展示文本带有原始码，映射到同一说明的多个错误码仍是不同的分组项（例如 `携号转网 [M2:0057]`、`携号转网 [M2:0157]`），不会合并成同名切片。

空失败原因在概览中以 `Unknown` 占位，而字典恰好有 `UNKNOWN`（暂无回执）条目且匹配大小写不敏感，若不排除会把占位值显示成 `暂无回执 [Unknown]`——既是误译（失败记录的空原因不是“暂无回执”，后者对应 `Success == null` 并另行计数），也会把占位值伪装成错误码。因此把占位值提取为常量 `UnknownFailureReason`，投影、归一与导出拆分共用，并在翻译时排除，行为与导出一致。

### 6. 导出链路不变

`SplitFailureReason` 仍使用 `TryGetDescription` 拆成“错误码（原始）/ 失败原因（中文说明）”两列，字典内容与导出行为不变。

## Risks / Trade-offs

- [值语义变化] 云MAS行的 `FailureReason` 不再是原始错误码 → 已知唯一消费方 mfe 同步改造，字段名与类型不变；未对本仓库与 `MASA.Stack.Sdks` 之外的其他仓库做全量扫描，合并前需确认没有其他系统读取该字段并依赖错误码。
- [请求与响应不对称] 筛选匹配原始值，响应展示文本 → 展示文本里已包含原始码，可直接复制筛选；按中文说明筛选仍不支持（Non-Goal）。
- [展示字符串变长] 列表列与饼图图例文本变长 → 饼图图例已配置 `overflow = break` 自动换行，列表沿用现有列渲染。
- [原始码不可结构化获取] 展示文本中的原始码仅供阅读，需要程序化使用时应使用导出的“错误码”列，或另行新增字段 → 目前无此需求。
- [同名字典大小写] 字典匹配大小写不敏感，展示的原始码保持存储大小写 → 两个仅大小写不同的存储值在概览中仍是不同分组项（与改动前分组行为一致）。

## Migration Plan

1. 发布后端：映射器返回格式、两个 query handler 翻译 `FailureReason`。无数据库 migration，无 PostgreSQL / SQL Server 影响，无 Dapr / scheduler / 消息发放行为变化。
2. `masa.stack.mfe` 跟进（另一仓库）：消息记录列表/详情、失败原因概览页面直接展示 `FailureReason`，删除 `Masa.Mc.Web.Admin/Global/YunMasFailureReasonMapper.cs` 与饼图 `UseFailureReasonMapping` 参数。
3. 发布顺序任意：后端先发时，旧版 mfe 的字典查找对已翻译文本不命中，按原文展示，显示正确；mfe 先发时，新版 mfe 在后端发布前展示原始错误码，降级但可用。
4. 回滚：回退后端则云MAS行恢复为原始错误码；若 mfe 已删除字典则界面展示原始错误码（可用但无中文），极端情况下从 mfe git 历史恢复字典。
