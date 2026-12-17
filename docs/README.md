# FolderLock 官网（v1.0.0 基础版 · Luminous 3D）

本目录是 FolderLock 官网的静态站点源码，也是 GitHub Pages 的发布目录。

**在线地址：** <https://qing071548.github.io/FolderLock/>

纯静态官网：无构建步骤、无后端、无第三方字体或 CDN，所有资源都在本目录内。

v1.0.0 基础版在极光主视觉之上集成了「单文件加密」「资源管理器右键菜单」和主界面的「访问官网 ↗」按钮；这是新的起点，后续更新将在此基础上继续迭代。

官网已升级为 Luminous 浅色 3D 玻璃视觉：用浅色渐变天空、磨砂玻璃卡片、立体光球与光环替代原来的暗色底，并保留指针视差、滚动显现、卡片倾斜、页签与截图灯箱等交互动效。视觉覆盖层在 `assets/css/luminous.css`，并已同步到 GitHub Pages。

大标题（首屏 h1、各章节 h2 与下载区标题）已整体收紧字号，首屏的“钥匙。”外加了渐变色和一笔手绘感下划线，避免标题压过正文与界面展示。

原来的纯文本使用说明已改为独立的阅读页面 `guide.html`：保留 README 的全部内容，同时加入目录、步骤卡片、玻璃提示框、命令复制按钮与移动端折叠目录。首页的“使用说明”“后台守护服务”和“安全与边界”入口均指向该页面，并在新标签页打开；说明页顶部另有“返回主页”按钮。`downloads/README.md` 仍原样保留供纯文本阅读，但页面上的说明链接不再指向它。

## 本地查看

直接双击 `index.html` 即可打开，无需安装依赖；已完成本地自动化回归、链接检查与 SHA-256 核对。

如需与线上一致的本地地址，可在仓库根目录运行：

```powershell
python -m http.server 8765 --bind 127.0.0.1 --directory docs
```

然后打开 `http://127.0.0.1:8765/`。

使用说明页面：`http://127.0.0.1:8765/guide.html`。

## 部署

仓库 `main` 分支的 `docs/` 目录是 GitHub Pages 的发布源，更新并推送到 `main` 后会自动重新发布。也可以把本目录（或 `gongj\FolderLock-website.zip` 解压后的内容）原样上传到任意静态托管，入口为 `index.html`，下载文件位于 `downloads/`。

GitHub Pages 目标地址已写进 `index.html`：`canonical`、`og:url` 使用 `https://qing071548.github.io/FolderLock/`，`og:image` 与 `twitter:image` 使用该地址下的 `assets/img/og-cover.png` 绝对 URL。以后如果绑定自定义域名，请同步更新这几处地址。目前没有写入统计代码或外部追踪。

## 文件说明

- `index.html`、`guide.html`：官网首页与使用说明页面。
- `assets/css/style.css`、`assets/css/luminous.css`、`assets/css/guide.css`：基础样式、Luminous 主题覆盖层与使用说明页面样式。
- `assets/js/main.js`、`assets/js/guide.js`：首页交互（视差、显现、灯箱、复制）与使用说明交互（目录高亮、命令复制、移动菜单）。
- `assets/img/`：品牌图标、三张 v1.0.0 真实界面截图、Open Graph 封面 `og-cover.png`。
- `downloads/`：Windows 完整包、源码包与单文件 exe（均为 v1.0.0）。
- 页面中展示的 SHA-256 与下载区文件一致；更新安装包时请同步替换 `downloads/` 中的文件并修改 `index.html` 中对应的校验值与文件大小。

## 已验证

- 桌面 1440×1000、移动 390×844，以及 320–1440 的多个宽度均无横向溢出。
- 本地链接全部 200；控制台、页面异常、失败请求均为 0。
- 新功能卡片、页签/键盘切换、截图灯箱（含 Esc 与键盘 Enter）、复制校验值（含 `file://` 回退）、移动菜单与滚动显现均纳入自动化检查。
- 使用说明页：桌面与移动端无横向溢出（320–1440），12 个本地链接全部 200，5 个章节 / 5 个子节 / 10 条目录链接，目录滚动高亮、命令复制（真实点击，剪贴板内容 619 字符）、移动菜单与折叠目录均已验证；无控制台错误、无缺失图片、无 Markdown 残留。
- 首页 4 个说明入口均带 `target="_blank" rel="noopener"`；真实点击后会新开 `guide.html#security-boundary` 标签并保留原首页，说明页头部“返回主页”按钮可回到 `index.html`。
- 主界面「访问官网 ↗」按钮已实机验证：点击后由系统默认浏览器打开线上官网。
