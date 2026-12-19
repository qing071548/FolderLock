# FolderLock 官网（v1.0.0 基础版 · Luminous 3D + 宣传片）

纯静态单页官网：无构建步骤、无后端、无第三方字体或 CDN，所有资源都在本目录内。包含 Luminous 浅色 3D 官网首页、独立使用说明页和按设备自动切换的 4K 60fps 宣传片。

> 线上地址：[FolderLock 官网](https://qing071548.github.io/FolderLock/) · 仓库：[qing071548/FolderLock](https://github.com/qing071548/FolderLock)。`main` 分支的 `docs/` 目录是 GitHub Pages 发布源，本目录与它保持同步。

## 本地查看

请通过本地 HTTP 服务打开（不要直接 `file://` 双击打开，浏览器会限制加密视频的 `fetch`）：

```powershell
python -m http.server 8767 --bind 127.0.0.1 --directory gongj\website
```

然后打开：

- 首页（含宣传片）：`http://127.0.0.1:8767/#film`
- 使用说明页：`http://127.0.0.1:8767/guide.html`

## 宣传片：按设备自动切换 + 播放保护

- **电脑端**（桌面 UA，宽度 > 760px）自动显示并静音播放横版 16:9 4K 60fps 宣传片；不显示、也不请求竖版。
- **手机端**（手机 UA、触摸平板，或宽度 ≤ 760px）自动显示并静音播放竖版 9:16 4K 60fps 宣传片；不显示、也不请求横版。
- 播放器按当前设备切换时会释放旧版本并载入新版本；同时只请求当前设备对应的加密数据文件。
- 加载时展示进度和转圈提示；自动播放被浏览器策略拦截时出现「点击播放」大按钮；自定义播放/暂停、拖动进度、静音开关和全屏按钮；关闭原生下载、画中画、投屏/远程播放，并拦截右键、拖拽和复制。
- 播放画面不叠加标题水印，也不显示片长/画质/适配卡片、设备状态胶囊、片下说明或保护提示文字，只保留视频本身和播放控件。
- 底部控制条（播放/暂停、时间、进度条、静音、全屏）在播放过程中空闲 2 秒后自动淡出隐藏；移动鼠标或触摸屏幕、键盘聚焦、暂停或拖动进度时重新显示。暂停时控制条保持显示；继续播放后重新开始 2 秒计时。

### 播放保护做到什么程度

视频源文件不会直接放在网站里供下载。页面使用两份 XOR 混淆后的 `.bin`（每份都有 4096 字节随机重复密钥）：

| 版本 | 文件 | 大小 | 原始分辨率/帧率 | 混淆文件 SHA-256 |
| --- | --- | --- | --- | --- |
| 电脑端 横版 | `assets/video/promo-desktop.bin` | 96,359,796 B | 3840×2160 / 60fps | `DF967D30446B425F9B0B09283D0B402E917C4E556F565467E4965C46A44B010F` |
| 手机端 竖版 | `assets/video/promo-mobile.bin` | 79,006,092 B | 2160×3840 / 60fps | `0F65D1126DDA4CA9083F8C5D2AC8C329537A144EB388AE921D2435EC3E5A8140` |

`assets/js/film.js` 在浏览器内存中流式 `fetch` 当前设备的 `.bin` 并做 XOR 解码，生成临时 `blob:` URL 后播放；页面不暴露可下载的 `.mp4` 地址，单独拿走 `.bin` 也无法播放。`assets/js/promo-config.js` 保存两份文件的路径、体积、分辨率和混淆密钥。

这是一层**基础防盗链/防盗下载保护**，不是 DRM，也不是“绝对偷不走”：能录屏、能读浏览器内存或使用能接管 `fetch`/MediaSource 的开发者工具，仍可捕获正在播放的画面和声音；任何在浏览器里播放的视频都无法对这类行为做技术性杜绝。当前做法针对的是常见下载小工具直接嗅探可播放的视频地址、右键另存为和直接嵌入下载链接。

在公共电脑上，记得退出登录并关闭浏览器；本次不把任何账号、令牌或临时文件留在网站目录内。

## 微信找回密码凭证页

- `recovery.html` 是单文件、自包含（内联 CSS 与 JavaScript）的静态微信找回凭证页。FolderLock 在“保存微信找回凭证”或密码重设成功后生成二维码，二维码链接形如 `recovery.html#t=<base64url(JSON)>`，其中只包含目标名称、类型、26 位找回密码和恢复记录标识。
- 凭证页在浏览器本地解析 URL 片段，显示 26 位找回密码（每 4 位用连字符分隔）和“复制找回密码”按钮，不上传任何数据、不需要登录。用户可用微信扫码打开后截屏或存进微信收藏。
- 找回密码是随机生成的 26 位恢复码，不是原解锁密码；软件只在 `data\recovery.xml` 保存找回密码校验值和加密封装的原主密钥，不保存明文密码或找回密码。找回成功后旧找回密码与旧密码失效，并产生新凭证。
- 本地联调时可用环境变量 `FOLDERLOCK_RECOVERY_BASE_URL=http://127.0.0.1:8767/recovery.html` 让 FolderLock 生成链接到本地预览服务器的二维码；正式版默认使用 `https://qing071548.github.io/FolderLock/recovery.html`。

## 文件说明

- `index.html`、`guide.html`、`recovery.html`：官网首页（含 FILM 区）、使用说明页面与单文件微信找回凭证页。使用说明入口在新标签页打开，说明页顶部有「返回主页」按钮。
- `assets/css/style.css`、`assets/css/luminous.css`、`assets/css/film.css`、`assets/css/guide.css`：基础样式、Luminous 主题、宣传片播放器与说明页样式。
- `assets/js/main.js`、`assets/js/guide.js`、`assets/js/promo-config.js`、`assets/js/film.js`：首页交互、说明页交互、宣传片配置、按设备载入/播放器逻辑；找回凭证页的解析与复制脚本内联在 `recovery.html` 中。
- `assets/img/`：品牌图标、三张 v1.0.0 真实界面截图、`og-cover.png`、宣传片封面 `promo-cover-desktop.jpg` / `promo-cover-mobile.jpg`。
- `assets/video/`：两份设备专用混淆视频 `promo-desktop.bin`、`promo-mobile.bin`。
- `downloads/`：Windows 完整包、源码包、单文件 exe、README（均为 v1.0.0，包含微信找回密码功能）。单文件 exe 已更新为带找回功能的版本；下载区的 SHA-256 与页面一致。
- Bilibili 发布物料（横/竖版 4K 60fps 原始 MP4、封面、海报、SRT 与发布文案）保留在本地发布目录 `gongj\FolderLock-promo-v1.0.0\`，不随静态网站仓库提交；网页播放使用 `assets/video/` 下的设备专用混淆流。

## 已验证（本地，headless Chrome）

- 桌面 1440×1000：自动选横版，只请求 `promo-desktop.bin`，输出分辨率 3840×2160，时长 156.16s，自动静音播放；竖版面板没有 `src` 且不请求。
- 手机 390×844（Android UA）：自动选竖版，只请求 `promo-mobile.bin`，输出分辨率 2160×3840，自动静音播放；横版面板没有 `src` 且不请求。
- 运行时把桌面视口切换为手机视口会释放横版、自动改播竖版并更新设备提示，切回桌面同样成立；切换期间无控制台错误。
- 自定义暂停/大播放按钮恢复、静音开关图标/文案、进度拖动至约 40%、防止右键/拖拽、`controlslist` 与画中画/远程播放禁用属性均通过。
- 内存中解码出的 Blob 重新取 SHA-256，分别与横/竖版原始 4K 文件完全一致（横版 `F919818E…2F1C`，竖版 `AC9B0FAA…95D2`）。
- 桌面/手机 QA 各 27 项通过；320/360/390/414/600/760/768/900/1024/1180/1440 等宽度无横向溢出；控制台错误 0。
- 清理界面后复测：DOM 中 `promo-watermark`、`film-facts`、`film-device-note`、`film-caption`、`film-guard`、`filmAspectLabel` 均为 0 个；桌面/手机仍只显示并自动静音播放对应版本（3840×2160 / 2160×3840，Blob 地址），另一版本没有 `src`、不加载，控制台错误 0，无横向溢出。
- 控制条自动隐藏 QA：桌面与手机均通过 12 项检查——无操作约 2 秒后 `is-controls-hidden` 生效且透明度过渡到 0；指针移动/触摸后重新显示并重新计时；暂停后控制条保持显示；继续播放约 2 秒后再次隐藏；无控制台错误。
- 全屏请求在 headless Chrome 中无法获得权限（浏览器限制），真实浏览器中可作为普通全屏按钮使用。
- 之前的 Luminous 首页 QA 与说明页 QA 仍通过：本地链接 200、移动菜单、目录高亮、命令复制、截图灯箱、新标签说明链接及返回主页按钮。
- 找回密码：40 项恢复自动化测试通过；桌面 1280 与手机 390 宽度下恢复凭证页 32 项 QA 通过（二维码可解码、页面显示 26 位找回密码、复制、错误链接/缺失数据的错误态、无横向溢出）；FolderLock 实机验证了保存凭证、主界面找回、旧密码拒绝、新密码解锁，以及解锁密码框的“找回密码”入口。

## 部署（GitHub Pages）

本目录就是 GitHub Pages 发布目录 `docs/` 的本地源。更新时把本目录同步到仓库 `docs/` 并推送到 `main`，GitHub Pages 会自动重新发布；入口为 `index.html`，下载文件位于 `downloads/`，视频在 `assets/video/`。静态服务器需要能提供这两个大型 `.bin` 文件（建议设置 `application/octet-stream`，并允许 GET）；播放器会一次性读入当前设备对应文件，不依赖 Range。本地完整发布包中另有包含视频流的 `gongj\FolderLock-website.zip`（约 177 MB，因超过 GitHub 单文件 100 MB 限制，不随仓库提交）。

线上地址已写进 `index.html`：`canonical`、`og:url` 使用 `https://qing071548.github.io/FolderLock/`，`og:image` 与 `twitter:image` 使用该地址下的 `assets/img/og-cover.png` 绝对 URL。两个 `.bin` 均小于 GitHub 的 100 MB 单文件限制。以后如果绑定自定义域名，请同步更新 canonical / og:url。
