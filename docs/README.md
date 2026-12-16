# FolderLock 官网（v1.3.1 · Aurora Edition）

本目录是 FolderLock 官网的静态站点源码，也是 GitHub Pages 的发布目录。

**在线地址：** <https://qing071548.github.io/FolderLock/>

纯静态单页官网：无构建步骤、无后端、无第三方字体或 CDN，所有资源都在本目录内。

v1.3 页面在 Aurora 极光主视觉之上加入了「单文件加密」和「资源管理器右键菜单」；v1.3.1 在主界面新增“访问官网 ↗”按钮，并把官网截图、文案与下载区同步到 v1.3.1。

## 本地查看

直接双击 `index.html` 即可打开，无需安装依赖；v1.3 的自动化回归在本地 HTTP 服务上完成；v1.3.1 更新文案、截图与下载文件后已完成本地链接和 SHA-256 核对。

如需与线上一致的本地地址，可在仓库根目录运行：

```powershell
python -m http.server 8765 --bind 127.0.0.1 --directory docs
```

然后打开 `http://127.0.0.1:8765/`。

## 部署

仓库 `main` 分支的 `docs/` 目录是 GitHub Pages 的发布源。更新本目录并推送到 `main` 后，GitHub Pages 会自动重新发布。

`index.html` 已把规范地址与社交分享地址指向 `https://qing071548.github.io/FolderLock/`：`canonical`、`og:url`、`og:image`、`twitter:image` 均使用该地址。以后如果绑定自定义域名，请同步更新这几处 URL。

## 文件说明

- `index.html`、`assets/css/style.css`、`assets/js/main.js`：页面、样式与交互。
- `assets/img/`：品牌图标、三张 v1.3.1 真实界面截图、Open Graph 封面 `og-cover.png`。
- `downloads/`：Windows 完整包、源码包、单文件 exe 与使用说明（`README.md`）。
- 页面中展示的 SHA-256 与下载区文件一致；更新安装包时请同步替换 `downloads/` 中的文件并修改 `index.html` 中对应的校验值与文件大小。

## 已验证

- 桌面 1440×1000、移动 390×844，以及 320、360、375、390、768、1024、1280、1440、1920 共 9 个宽度均无横向溢出。
- 本地链接全部 200；控制台、页面异常、失败请求均为 0。
- 新功能卡片、页签切换、截图灯箱（含 Esc 与键盘 Enter）、复制校验值、移动菜单与滚动显现均通过自动化检查。
- 主界面“访问官网 ↗”按钮已实机验证：点击后由系统默认浏览器打开线上官网。
