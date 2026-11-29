# EPLAN 2024 离线控制程序（offhost）

本程序通过 EPLAN 官方 .NET 离线 API（`EplApplication.Init`）在后台启动 EPLAN 引擎，用来修改图纸、重算连接、更新报表和导出 PDF，运行时不打开 EPLAN 界面。

## 文件
| 文件 | 作用 |
|---|---|
| `offhost.cs` | 源码（C#，.NET Framework 4.8，x64） |
| `offhost.exe` / `offhost.exe.config` | 编译结果和运行配置（config 里关闭了并发 GC，可以减少崩溃） |
| `q.sh` | 提交命令并等待结果：`./q.sh 编号_名称 "命令1" "命令2" ...` |
| `queue\` | 命令队列：`*.cmd` 为待执行，`*.res` 为结果，`*.done` 为已完成 |
| `host.log` | 运行日志 |
| `..\s8\*.cs` | 实际操作脚本（导出连接、写线号、画图、改功能文本等） |
| `..\s7\target.txt` | 脚本操作的目标项目（.elk 路径） |

## 使用
1. 先关闭 EPLAN 界面里的这个项目，因为离线程序以独占方式打开项目。动手改之前先备份 `.elk` 和 `.edb`。
2. 启动：`cd /d/work/epprj/_gen/off && ./offhost.exe 30`（后台运行；空闲 30 分钟后自动退出，初始化约 18 秒）。
3. 提交命令，例如：
   ```
   ./q.sh 010_open "open|D:\work\epprj\Y011\ZB_Y011_20261127.elk"
   ./q.sh 020_dump "script|D:/work/epprj/_gen/s8/conn_dump.cs|ConnDump|D:/work/epprj/_gen/s8/conn_res.json"
   ./q.sh 030_gen  "action|generate /TYPE:CONNECTIONS /REBUILDALLCONNECTIONS:1 /PROJECTNAME:\"D:\work\epprj\Y011\ZB_Y011_20261127.elk\""
   ./q.sh 040_out  "reports|D:\work\epprj\Y011\ZB_Y011_20261127.elk" "pdf|D:\work\epprj\Y011\ZB_Y011_20261127.elk|D:\work\epprj\_renders\wire\ZB_Y011_20261127_整合.pdf"
   ./q.sh 990_end  "close|D:\work\epprj\Y011\ZB_Y011_20261127.elk" "quit"
   ```
4. 修改会直接写入项目文件，离线模式下没有 Ctrl+S 这一步。

## 命令
`open|elk[|ro|std]`（默认独占；ro 为只读，EPLAN 界面开着项目时也能读数据）、`script|cs文件|类名|结果文件`、`action|EPLAN命令行动作`、`reports|elk`、`pdf|elk|输出pdf`、`close|elk`、`quit`、`ping`

## 重新编译
```
B="D:/Program Files/EPLAN/Platform/2024.0.3/Bin"
/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe -nologo -platform:x64 -target:exe -out:offhost.exe \
  "-r:$B/Eplan.EplApi.Starteru.dll" "-r:$B/Eplan.EplApi.Systemu.dll" "-r:$B/Eplan.EplApi.DataModelu.dll" \
  "-r:$B/Eplan.EplApi.HEServicesu.dll" "-r:$B/Eplan.EplApi.AFu.dll" "-r:$B/Eplan.EplApi.Baseu.dll" offhost.cs
```
注意：EPLAN 的 Bin 路径必须指向产品目录 `D:\Program Files\EPLAN\Electric P8\2024.0.3\Bin`。指向 Platform 目录会报 "Variant not valid"。

## 已知问题
- 离线模式下打开、关闭和读写数据都需要 LockingStep，程序和脚本里已经加了。
- 一次读取大量属性时，偶尔会在 clr.dll 中崩溃（EPLAN 界面里也出现过）。崩溃前的修改已经保存。处理方法：把 `queue\` 里残留的 `.cmd` 移走，重新启动程序，重新 open，再重试。
- 对象 ID（例如 `65/18/123/0`）每次打开项目都会变，导出数据和写回必须在同一次运行中完成。
