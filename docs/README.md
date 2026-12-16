# FolderLock 官网（v1.2 · Aurora Edition）

本目录是 FolderLock 官网的静态站点源码，也是 GitHub Pages 的发布目录。

**在线地址：** <https://qing071548.github.io/FolderLock/>

纯静态单页官网：无构建步骤、无后端、无第三方字体或 CDN，所有资源都在本目录内。

## 本地查看

直接双击 `index.html` 即可打开（`file://` 下导航、截图切换、灯箱和复制回退均已验证）。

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
- `assets/img/`：品牌图标、三张 v1.2 真实界面截图、Open Graph 封面 `og-cover.png`。
- `downloads/`：Windows 完整包、源码包、单文件 exe 与使用说明。
- 页面中展示的 SHA-256 与下载区文件一致；更新安装包时请同步替换 `downloads/` 中的文件并修改 `index.html` 中对应的校验值与文件大小。

## 已验证

- 桌面 1440×1000、移动 390×844，以及 320–1280 共 11 个宽度均无横向溢出。
- 本地链接全部 200；控制台、页面异常、失败请求均为 0。
- 页签/键盘切换、截图灯箱（含 Esc 与键盘 Enter）、复制校验值（含 `file://` 回退）、移动菜单与滚动显现均通过自动化检查。
