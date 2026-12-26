<p align="center">
  <img src="docs/assets/yejian.svg" width="100%" alt="页间 Yejian · 变形金刚 IDW G1 漫画阅读器">
</p>

<p align="center">
  <strong>专为《变形金刚》IDW G1 漫画设计的 Windows 双页阅读器</strong><br>
  从《威震天本纪》到《失落之光》，沿着 13 个阶段、36 个时段、431 个阅读节点追踪每一条故事线。
</p>

<p align="center">
  <a href="#快速开始"><strong>快速开始</strong></a>　·　
  <a href="https://github.com/frankfan114/Yejian/wiki/Reading-Order"><strong>阅读年表</strong></a>　·　
  <a href="docs/Home.md"><strong>使用手册</strong></a>　·　
  <a href="http://www.transfans.com.cn/thread-7198.htm?sort=desc#postlist"><strong>漫画下载 · 塞联阵 ↗</strong></a>
</p>

## 读完《难以置信》第 22 期，下一本看什么？

| 你想怎么读 | 在页间里这样走 |
| --- | --- |
| 跟着完整故事走 | 按默认指南翻过末页，接读 [《随时变形状》第 17 期](docs/Reading-Order.md#05-双线启航)。 |
| 只追《难以置信》 | 点「同系列 → 下一章」，跳到 [《黑暗塞伯坦》第 2 回](docs/Reading-Order.md#06-黑暗塞伯坦)，也就是《难以置信》第 23 期。 |
| 看看另一边发生了什么 | 点「同期故事」，对照《随时变形状》第 17–22 期。看完点「返回原页」，接着读。 |

## 在故事树上换线

点「时间树」看故事在哪里分开、在哪里汇合。冰蓝代表主线，红色代表支线，紫色代表联动。点任意已匹配的期号即可打开本地漫画。

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/timeline-dark.png">
  <img src="docs/assets/timeline-light.png" width="100%" alt="页间时间树的双线启航阶段，《难以置信》《随时变形状》和《英雄记》并排分支">
</picture>

<details>
<summary><strong>查看横向树和线路图</strong></summary>

**横向树**　从阶段展开到时段、系列和单期。收起已经看完的分支，保留正在追的故事。

![按阶段和系列逐层展开的横向树](docs/assets/branches.png)

**线路图**　每条纵线对应一个系列。沿线往下读，或顺着虚线找到同一时段的其他作品。

![沿线路图对照同时期的不同系列](docs/assets/routes.png)

</details>

以上界面使用演示书库渲染。页间跟随 Windows 的深浅色设置，未匹配到文件的期号会变灰，连读时自动跳过。

## 快速开始

1. 在 64 位 Windows 10 或 11 上准备好 .NET Framework 4.8 和 .NET SDK 7 或更新版本。下载并解压[项目源码](https://github.com/frankfan114/Yejian/archive/refs/heads/main.zip)，在项目根目录打开 PowerShell。
2. 运行以下命令构建并启动阅读器。

   ```powershell
   .\build.ps1 -Test
   .\bin\Yejian.exe
   ```

3. 拖入图片文件夹、ZIP、CBZ 或 PDF 即可阅读。按 <kbd>0</kbd> 让双页完整适配窗口，按 <kbd>F11</kbd> 全屏，按住 <kbd>Shift</kbd> 查看局部细节。
4. 要按年表连读，照着[映射示例](examples/library.example.xml)配置书库，在故事树中点「选择书库」。[查看接入步骤和快捷键](docs/Home.md#接入书库)。

**还没有书库？** 可以先浏览 [13 个阶段的完整年表](docs/Reading-Order.md)，或直接去 [双线启航](docs/Reading-Order.md#05-双线启航) · [组合金刚之战](docs/Reading-Order.md#08-组合金刚之战) · [终局](docs/Reading-Order.md#13-终局)。

## 漫画与阅读指南

漫画下载请查看 [塞联阵 · IDW G1 变形金刚漫画汉化作品索引](http://www.transfans.com.cn/thread-7198.htm?sort=desc#postlist)。该帖收录 IDW 1.0 和 2.0，页间内置年表对应 **IDW 1.0（2005–2018）**。索引与年表的收录范围不同，部分联动特刊没有单独列出。

页间是非官方同好项目。阅读顺序根据 TFMEMORY、塞联阵署名的指南整理。仓库提供阅读器和文字索引，不含漫画、扫描页或个人书库。阅读进度仅保存在本机。

[Wiki](https://github.com/frankfan114/Yejian/wiki)　·　[维护阅读指南](docs/Home.md#维护指南和-wiki)　·　[Windows 构建与测试](https://github.com/frankfan114/Yejian/actions/workflows/windows.yml)
