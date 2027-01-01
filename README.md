<p align="center">
  <img src="docs/assets/idw.svg" width="100%" alt="IDW漫画阅读器 · 变形金刚 IDW G1">
</p>

<p align="center">
  <strong>IDW漫画阅读器 · 专为《变形金刚》IDW G1 漫画设计的 Windows 阅读器</strong><br>
  从《威震天本纪》到《失落之光》，沿着 13 个阶段、36 个时段、431 个阅读节点追踪每一条故事线。
</p>

<p align="center">
  <a href="#快速开始"><strong>快速开始</strong></a>　·　
  <a href="https://github.com/frankfan114/IDW-Comic-Reader/wiki/Reading-Order"><strong>阅读年表</strong></a>　·　
  <a href="docs/Home.md"><strong>使用手册</strong></a>　·　
  <a href="http://www.transfans.com.cn/thread-7198.htm?sort=desc#postlist"><strong>漫画下载 · 塞联阵 ↗</strong></a>
</p>

## 读完《难以置信》第 22 期，下一本看什么？

| 你想怎么读 | 阅读路径 |
| --- | --- |
| 跟着完整故事走 | 按默认指南翻过末页，接读 [《随时变形状》第 17 期](docs/Reading-Order.md#05-双线启航)。 |
| 只追《难以置信》 | 点「同系列 → 下一章」，跳到 [《黑暗塞伯坦》第 2 回](docs/Reading-Order.md#06-黑暗塞伯坦)，也就是《难以置信》第 23 期。 |
| 看看另一边发生了什么 | 点「同期故事」，对照《随时变形状》第 17–22 期。看完点「返回原页」，接着读。 |

## 在 iPad 上离线读

电脑打开书库，在 **平板阅读** 中选择家庭 Wi-Fi，勾选 **在此网络打开阅读器时自动共享**，点 **开启共享**。平板扫码或输入配对码一次，收藏浏览器地址。以后电脑打开阅读器，平板用同一浏览器打开收藏即可。

**在 Edge 里自动续读**　如果已有 `IDW-Library.zip`，用 iPad 上的 Edge 打开 [我的漫画书库](https://frankfan114.github.io/IDW-Comic-Reader/library.html)，点 **选择 ZIP 并缓存整套**。选一次文件，等「离线就绪」后收藏此页。下次从同一浏览器打开就能继续读。缓存需要约一份 ZIP 大小的额外空间。

**保留原文件**　电脑开启共享后，用平板浏览器打开局域网地址，点 **↓ 存到文件**。下载完成后可以关闭电脑。若想节省空间，打开上方书库，点「仅读取」，每次重开时选择一次 ZIP。有「记住原文件」按钮的浏览器也可以在取得授权后直接重开原文件。

**存到 Safari**　也可从电脑的局域网页面直接缓存到 [离线阅读器](https://frankfan114.github.io/IDW-Comic-Reader/)。网站数据仅在当前浏览器中使用，清理后可能失去缓存和进度。「文件」中的原 ZIP 会保留。[查看配对、进度和网络说明](docs/Home.md#平板阅读)

## 在故事树上换线

点「时间树」看故事在哪里分开、在哪里汇合。冰蓝代表主线，红色代表支线，紫色代表联动。点任意已匹配的期号即可打开本地漫画。

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/timeline-dark.png">
  <img src="docs/assets/timeline-light.png" width="100%" alt="时间树的双线启航阶段，《难以置信》《随时变形状》和《英雄记》并排分支">
</picture>

<details>
<summary><strong>查看线路图</strong></summary>

每条纵线对应一个系列。沿线往下读，或顺着虚线找到同一时段的其他作品。

![沿线路图对照同时期的不同系列](docs/assets/routes.png)

</details>

以上界面使用演示书库渲染。阅读器跟随 Windows 的深浅色设置，未匹配到文件的期号会变灰，连读时自动跳过。

## 快速开始

1. 在 64 位 Windows 10 或 11 上准备好 .NET Framework 4.8 和 .NET SDK 7 或更新版本。下载并解压[项目源码](https://github.com/frankfan114/IDW-Comic-Reader/archive/refs/heads/main.zip)，在项目根目录打开 PowerShell。
2. 运行以下命令构建并启动阅读器。

   ```powershell
   .\build.ps1 -Test
   .\bin\IDW漫画阅读器.exe
   ```

3. 拖入图片文件夹、ZIP、CBZ 或 PDF。启动时以单页铺满窗口宽度，按 **F** 全屏时铺满当前显示器宽度。按 **R** 看完整一页，**X** 恢复适宽，**P** 切换单双页，**H** 查看快捷键。
4. 想按年表连读，可先[接入书库](docs/Home.md#接入书库)。按 **T** 打开时间树，**M** 切到线路图，**C** 查看同期故事。

用 **A / D** 或 **← / →** 翻页。单页模式一次一页，双页模式一次一屏。整页适屏时也可以按 **W / S** 或 **↑ / ↓** 翻页。长按不会连续翻页。

**避免误跳**　单按 Home 或 End 不会跳页。用 **Ctrl + Home / End** 跳到首末页。按 **G** 输入页码，同章或相邻章节按 **Enter** 即可。目标相隔至少两章时，用 **Ctrl + Enter** 跳转，弹窗会询问是否返回。按 **Ctrl + Z** 回到原页，按 **Esc** 留在这里。

点击漫画画面或滚动鼠标滚轮都不会翻页。放大后可以拖动画面或用滚轮上下滚动，**Ctrl + 滚轮** 调整倍率。

轻按 **Shift** 开关放大镜。开启后用 **W / S** 或 **↑ / ↓** 上下移动，**A / D** 或 **← / →** 仍然翻页。

在顶栏「放大镜」中可以独立设置倍率和取景宽度。**100% 取景**始终显示单页从左到右的完整宽度，镜框随倍率自动缩放。窗口放不下时会临时降低倍率，保留完整取景。

**还没有书库？** 可以先浏览 [13 个阶段的完整年表](docs/Reading-Order.md)，或直接去 [双线启航](docs/Reading-Order.md#05-双线启航) · [组合金刚之战](docs/Reading-Order.md#08-组合金刚之战) · [终局](docs/Reading-Order.md#13-终局)。

## 漫画与阅读指南

漫画下载请查看 [塞联阵 · IDW G1 变形金刚漫画汉化作品索引](http://www.transfans.com.cn/thread-7198.htm?sort=desc#postlist)。该帖收录 IDW 1.0 和 2.0，内置年表对应 **IDW 1.0（2005–2018）**。索引与年表的收录范围不同，部分联动特刊没有单独列出。

IDW漫画阅读器是非官方同好项目。阅读顺序根据 TFMEMORY、塞联阵署名的指南整理。仓库提供阅读器和文字索引，不含漫画、扫描页或个人书库。每本书的阅读进度保存在电脑本地。

[Wiki](https://github.com/frankfan114/IDW-Comic-Reader/wiki)　·　[Windows 构建与测试](https://github.com/frankfan114/IDW-Comic-Reader/actions/workflows/windows.yml)
