# 266 WCS 触发拍照

WCS 后端接口文件集中在 `TrayScanStandard/Apis/wcs/`：`WcsController.cs` 为拍照入口，`QRCodeResult.cs` 为响应模型，`ErrorType.cs` 为现有错误码。命名空间为 `TrayScanStandard.Apis.Wcs`，后续 PLC 接口按同级 `Apis/plc/` 组织。

在“程序参数设定”中选择 `wcs触发`，填写“本地 HTTP 监听端口”，只有切换通信方式需要保存并重启；本地监听端口修改后保存即生效。默认模式为 WCS，默认端口为 50005；已有配置没有通信模式字段时也按 WCS 启动。

`plc触发` 已接入245兼容的 Modbus TCP + WCS Socket 流程，参数和协议见 [PLC/WCS开发文档](plc-wcs-development.md)。选择并保存后重启将拒绝 WCS HTTP 拍照请求。编辑或保存模式不会切换本次运行的通信方式；端口保存后即时重新监听，HTTP拍照进行中会提示稍后保存。

## 调用

WCS 使用 POST 请求以下任意一个地址，无须请求正文：

```text
http://<扫码电脑IP>:50005/CaptureImage
http://<扫码电脑IP>:50005/CaptureImage/0
```

第二种地址兼容参考 243 的 `/CaptureImage/{port1}` 路径。`port1` 仅保留兼容，不修改监听端口。现有带 `?port1=0` 的调用也可继续使用。

请求调用现有 `DetectCCDCommand` 完成拍照及识别，结果按 1 开始的通道号返回，并保存扫码日志。例如：

```json
{"errorCode":0,"data":{"1":"CELL-001","2":"ERROR","3":"CELL-003"}}
```

保持 266 的错误码：0 表示检测流程返回结果（仍需检查各通道的 ERROR），1 表示拍照/识别或结果保存失败，2 表示未选择电芯型号。未识别的通道返回 `ERROR`。

初始化尚未完成返回 HTTP 503；同一时间已有 WCS 拍照任务或当前启动模式为 PLC 时返回 HTTP 409。失败信息写入程序日志，接口不等待人工关闭弹窗。

## 现场前提

先选择正确的电芯型号及 ROI、连接相机并启用相机，确认光源和算法正常。真实扫码需要可用的 VisionMaster 加密狗。验证项目使用真实 HTTP 和独立 SQLite 数据库，只替换硬件识别处理器，不代表现场相机已完成联调。

## 验证命令

```powershell
dotnet run --project verification\WcsInteraction\WcsInteraction.csproj
```

覆盖旧配置默认值、草稿及重启生效、无效端口、两种路由、返回格式、扫码日志、初始化、失败、并发及客户端取消，并加载生产使用的 MediatR 日志管道。
