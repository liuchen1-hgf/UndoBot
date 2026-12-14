# UndoBot 0.6.0 · 场景测试与历史性能对照

2026-12-13。本机 Windows，桌面 Excel、Word 16.0、WPF 与 Python Pillow，使用隔离生成的虚构电商数据。没有接入客户资料，也没有真人效率实验。

## 哪些结果经过核对

| 环节 | 操作和结果 |
|---|---|
| 留底 A | 505 个文件，72,896,213 字节。原件占 72,178,393 字节，重复留底新增原件为零。独占锁定报价表时拒绝留底。 |
| 批处理 B | 报价变为 3.95，修改说明、100 份 CSV，移动 60 张图，缩小 30 张图，模拟误删 PDF。505 个文件，新增原件 121,348 字节。 |
| 人工复核 C | Word 写入第三版，改回 1 份 CSV，增加审核意见。506 个文件。三版比较识别 60 个疑似移动、130 个修改、1 个移除、1 个新增及 3 个后续变化。 |
| 批量选择 | 搜索 .csv 后选中 99 项，人工复核项保持锁定。撤销后回到零项。搜索工作簿得到 3 份记录、2 种内容。 |
| 交付 | 恢复工作簿、005 图片路径、084 图片分辨率和 PDF。以 C 为基础独立计算预期清单，507 个文件逐项比对路径与 SHA-256，WPF 导出相同，输入摘要不变。 |
| 文件实开 | Excel 复核 C2 为 39.5、D2 公式为 =B2*C2、值 474。Word 为“交付说明：审核通过，保留第三版。” Pillow 解码 084 为 1280×960、085 为 320×240。ZIP 通过 CRC，PDF 检查文件头与摘要。 |
| 源目录离线 | 将测试源改名后，用查文件单独取回 084，用整版导出恢复 A。分别耗时 128 和 2074 毫秒。1 和 505 个文件均逐一匹配。 |
| 独立复核 | Python SQLite 对 A、repeat、B 运行完整性检查，全部路径与摘要和原始清单一致。证据包只含相对路径及 SHA-256。 |

## 0.6 实测范围

新版对照窗口识别价格表 C2 为输入值改动，D2 为公式缓存变化。操作结束时与当前一致，后续变化为零。查找报价表时 3 份记录合并成 2 项。桌面测试直接打开预览组件，验证搜索与显示。另用演示工作簿测试公式改写与人工复核发生在不同阶段的情况。

本轮早期构建创建 A、repeat 和 B，最终构建复读这些记录，完成 WPF 交付和离线恢复。引擎单轮三版比较耗时 968 毫秒，生成目录耗时 2867 毫秒，不能据此推算其他机器上的速度。下表仅保留 0.5 发布时的数据，本轮未测 0.6 重复留底加速比。

## 0.4 与 0.5 重复留底历史对照

从 0.4.0 源码包重编译基准程序。两份相同的 A 样本、不同已填充的本地保护库。每次独立进程，计时从引擎调用前到保护完成，不含界面、启动和末尾统计。最终五轮每轮互换先后，奇数轮先旧版。单位为毫秒。

| 构建 | 1 | 2 | 3 | 4 | 5 | 中位数 |
|---|---:|---:|---:|---:|---:|---:|
| 0.4.0 | 3898 | 3828 | 3868 | 3708 | 3703 | 3828 |
| 0.5.0 | 1811 | 1779 | 1937 | 1853 | 1775 | 1811 |

中位耗时减少 52.7%。各轮新增原件均为零，仍会写入新清单。新版最多四路并行读取，复用线程缓冲区，已有共享内容只在提交前集中校验一次，仍复核源文件。没有用时间戳替代内容摘要。

这是热缓存、单机、单一文件组合的结果。独立开发轮为 3861 对 1905 毫秒。初次留底受环境波动明显，没有足够的交替样本证明首次加速。测试期间有其他进程活动。场景验收分阶段进行，A 和重复记录由早期开发构建产生，B 使用并行读取构建，最后的桌面交付、离线恢复和性能复测使用发行代码。

## 复现方法（源码包）

需本机 Windows、PowerShell、可用的 Excel 和 Word 桌面版、Python 3 和 Pillow。仅对新建虚构目录运行。下列命令在源码根目录执行；每一步成功后再执行下一步，保留输出用于复核。保护库和输出均在隔离根目录。测试结束后会保留这些文件，建议预留 1 GiB 空间。

```powershell
./build.ps1 -Test
$r = Join-Path $env:TEMP ([guid]::NewGuid().ToString())
$s = Join-Path $r 'source'
New-Item -ItemType Directory -Path $s -Force
New-Item -ItemType File -Path (Join-Path $r '.undobot-fixture')
./test/Office.ps1 -Root $s -Phase create
python -X utf8 test/field.py $r prepare
./bin/Field.exe $r locked
./bin/Field.exe $r A
./bin/Field.exe $r repeat
./test/Office.ps1 -Root $s -Phase process
python -X utf8 test/field.py $r process
./bin/Field.exe $r B
./test/Office.ps1 -Root $s -Phase review
python -X utf8 test/field.py $r review
./bin/Field.exe $r deliver
python -X utf8 test/field.py $r check
$d = Join-Path $r (Get-Content (Join-Path $r 'delivery.txt') -Raw)
./test/Office.ps1 -Root $d -Phase verify
./bin/Tests.exe field-ui (Join-Path $r 'ui-test') $r
python -X utf8 test/field.py $r ui-check
```

确认 $s 是本次新建的测试源目录后，在资源管理器中将该测试目录从 source 重命名为 source-offline。依次运行 `./bin/Field.exe $r one`、`./bin/Field.exe $r restore` 和 `python -X utf8 test/field.py $r recovery`。测试脚本不会自动删除样本。不同 Office 版本生成的文件内部时间信息可能不同，测试使用本轮实际生成的基线进行校验。

最后在源码目录执行以下命令独立核验。

    python -X utf8 test/evidence.py $r ui-test (Join-Path $r 'evidence.zip')

基准可将 prepare 后的 source 分别复制到两个新建且带 .undobot-fixture 的目录，先分别运行一次 Field.exe 的 A，再交替执行各自的 repeat。
