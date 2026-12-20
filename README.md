# Silksong Mods

《空洞骑士：丝之歌》的 BepInEx 5 模组源码。当前下载包包含 FaceAssist 3.25.0 和 AirChain 1.21.0，新增远航者纹章自动下刺适配。

## 安装

从 GitHub Releases 下载 ZIP，解压到使用中的 BepInEx 根目录，使包内的 `plugins` 与现有目录合并。Steam 直启和 r2modman 使用各自的 BepInEx 目录。重新启动游戏后加载。

普通模式由玩家控制移动。R3 短按切换吸附，R3 长按或 F7 切换极速。下载包需要预装 BepInEx 5。

## 构建与测试

在 Windows 上使用 Python 3.11+ 和 .NET Framework 4 C# 编译器。将 `paths.example.json` 复制为 `paths.json` 并填写实际 BepInEx 路径，运行 `python -X utf8 mod.py build`。运行 `python -X utf8 mod.py test` 可执行逻辑回归，无需游戏安装。日志可通过 `python -X utf8 scripts/stats.py path/to/LogOutput.log` 分析。

远航者专项模拟和回归已通过。直接命中率 ≥99%、120 ms 内同主体续击率 ≥95%、同主体伤害间隔中位数 ≤20 ms 待实战验收。
