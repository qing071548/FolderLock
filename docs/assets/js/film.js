/* FolderLock promo film — device-aware, one version at a time.
 *
 * The desktop build and the mobile build are delivered as two separate,
 * obfuscated blobs. Only the build that matches this device is requested at
 * all. The bytes are fetched as a stream, XOR-decoded in memory, and handed
 * to the <video> through a temporary blob URL.
 *
 * This is not DRM: a visitor who controls the browser can always record what
 * is played. It does stop ordinary download tools from sniffing a playable
 * .mp4 URL and makes the delivered file unplayable on its own.
 */
(function () {
  "use strict";

  var MEDIA = window.FolderLockPromoMedia;
  var root = document.documentElement;
  var film = document.getElementById("film");
  if (!film || !MEDIA) return;

  var stage = film.querySelector("[data-promo-stage]");
  var note = document.getElementById("filmDeviceNote");
  var noteWrap = note ? note.closest(".film-device-note") : null;
  var aspectLabel = document.getElementById("filmAspectLabel");
  var caption = document.getElementById("filmCaption");
  var aspectText = {
    desktop: "电脑端 · 横版",
    mobile: "手机端 · 竖版"
  };
  var deviceName = {
    desktop: "电脑端",
    mobile: "手机端"
  };
  var versionName = {
    desktop: "横版",
    mobile: "竖版"
  };

  var active = null;
  var switchTimer = 0;
  var runId = 0;
  var embedded = false;
  try {
    embedded = window.top !== window.self;
  } catch (err) {
    embedded = true;
  }

  function panelFor(device) {
    return film.querySelector('.promo-video[data-promo="' + device + '"]');
  }

  function partsFor(device) {
    var panel = panelFor(device);
    if (!panel) return null;
    var video = panel.querySelector("video");
    return {
      device: device,
      panel: panel,
      video: video,
      loading: panel.querySelector("[data-promo-loading]"),
      progress: panel.querySelector("[data-promo-progress]"),
      bar: panel.querySelector("[data-promo-bar]"),
      error: panel.querySelector("[data-promo-error]"),
      bigPlay: panel.querySelector("[data-promo-bigplay]"),
      toggle: panel.querySelector("[data-promo-toggle]"),
      time: panel.querySelector("[data-promo-time]"),
      seek: panel.querySelector("[data-promo-seek]"),
      mute: panel.querySelector("[data-promo-mute]"),
      fullscreen: panel.querySelector("[data-promo-fullscreen]"),
      controls: panel.querySelector("[data-promo-controls]"),
      initialProgress: null,
      objectUrl: "",
      controller: null,
      receiving: false,
      loaded: false,
      duration: 156.1667,
      configured: false,
      controlsTimer: 0
    };
  }

  function formatTime(seconds) {
    var s = isFinite(seconds) && seconds > 0 ? Math.floor(seconds) : 0;
    var m = Math.floor(s / 60);
    s = s % 60;
    return (m < 10 ? "0" : "") + m + ":" + (s < 10 ? "0" : "") + s;
  }

  function setIcon(button, id) {
    if (!button) return;
    var use = button.querySelector("use");
    if (use) use.setAttribute("href", id);
  }

  function setNote(text, device) {
    if (note) note.textContent = text;
    if (noteWrap) noteWrap.setAttribute("data-device", device || "");
  }

  function setAspect(device) {
    if (aspectLabel) aspectLabel.textContent = aspectText[device];
    if (caption) caption.textContent = deviceName[device] + " · 自动显示并播放" + versionName[device] + " 4K 60fps 宣传片";
  }

  function detectDevice() {
    var ua = navigator.userAgent || "";
    var uaMobile = navigator.userAgentData && navigator.userAgentData.mobile;
    var phoneUA = /Android|iPhone|iPod|Mobile|HarmonyOS|Windows Phone/i.test(ua);
    // iPadOS 13+ reports a Mac UA; touch support and a tablet-sized viewport
    // distinguish it from a desktop computer.
    var touchTablet = navigator.maxTouchPoints > 1 && window.matchMedia("(max-width: 1024px) and (pointer: coarse)").matches;
    return uaMobile || phoneUA || touchTablet || window.innerWidth <= 760 ? "mobile" : "desktop";
  }

  function resetPanel(parts) {
    var video = parts.video;
    if (!video) return;

    if (parts.controller) {
      try { parts.controller.abort(); } catch (err) {}
      parts.controller = null;
    }
    parts.receiving = false;
    if (parts.controlsTimer) {
      clearTimeout(parts.controlsTimer);
      parts.controlsTimer = 0;
    }

    try { video.pause(); } catch (err) {}
    video.removeAttribute("src");
    video.load();
    if (parts.objectUrl) {
      URL.revokeObjectURL(parts.objectUrl);
      parts.objectUrl = "";
    }

    parts.loaded = false;
    parts.receiving = false;
    parts.panel.classList.remove("is-ready", "is-paused", "is-error", "is-waiting", "is-controls-hidden");
    if (parts.error) parts.error.hidden = true;
    if (parts.progress) parts.progress.textContent = parts.initialProgress || "4K · 60fps · 首次加载请稍候";
    if (parts.bar) parts.bar.style.width = "0%";
    if (parts.seek) {
      parts.seek.value = "0";
      parts.seek.style.setProperty("--seek", "0%");
      parts.seek.setAttribute("aria-valuetext", "00:00 / 02:36");
    }
    if (parts.time) parts.time.textContent = "00:00 / 02:36";
    if (parts.toggle) parts.toggle.setAttribute("aria-label", "播放");
    if (parts.mute) parts.mute.setAttribute("aria-label", "开启声音");
    setIcon(parts.toggle, "#i-play");
    setIcon(parts.mute, "#i-volume-off");
    if (parts.fullscreen) parts.fullscreen.setAttribute("aria-label", "全屏播放");
  }

  function fail(parts, message) {
    if (!parts) return;
    parts.loaded = false;
    parts.receiving = false;
    parts.panel.classList.remove("is-ready", "is-paused");
    parts.panel.classList.add("is-error");
    if (parts.error) {
      var line = parts.error.querySelector("span");
      if (line) line.textContent = message || "请检查网络连接后刷新重试。";
      parts.error.hidden = false;
    }
    setNote(deviceName[parts.device] + " · 宣传片载入失败，请刷新重试", parts.device);
  }

  function paintFrame(parts) {
    var video = parts.video;
    var duration = isFinite(video.duration) && video.duration > 0 ? video.duration : parts.duration;
    parts.duration = duration;
    var now = isFinite(video.currentTime) ? video.currentTime : 0;
    var fraction = duration > 0 ? Math.max(0, Math.min(1, now / duration)) : 0;
    if (parts.time) parts.time.textContent = formatTime(now) + " / " + formatTime(duration);
    if (parts.seek && !parts.seeking) {
      parts.seek.value = String(Math.round(fraction * 1000));
      parts.seek.style.setProperty("--seek", (fraction * 100).toFixed(2) + "%");
      parts.seek.setAttribute("aria-valuetext", formatTime(now) + " / " + formatTime(duration));
    }
    var paused = video.paused || video.ended;
    parts.panel.classList.toggle("is-paused", paused);
    if (parts.toggle) {
      parts.toggle.setAttribute("aria-label", paused ? "播放" : "暂停");
      setIcon(parts.toggle, paused ? "#i-play" : "#i-pause");
    }
  }

  function play(parts) {
    var video = parts.video;
    if (!video) return;
    if (!parts.loaded) {
      // A click is also the perfect moment to retry a previously failed load.
      if (parts.panel.classList.contains("is-error")) loadDevice(parts.device, true);
      return;
    }
    var promise = video.play();
    if (promise && typeof promise.catch === "function") {
      promise.catch(function () {
        // Autoplay policy or an unsupported codec: expose the big play button
        // so the visitor can try once more with a gesture.
        parts.panel.classList.add("is-paused");
        if (active === parts.device) {
          setNote(deviceName[parts.device] + " · 已暂停" + versionName[parts.device] + " 4K 60fps 宣传片", parts.device);
        }
      });
    }
  }

  function togglePlay(parts) {
    if (!parts || !parts.loaded) return;
    if (parts.video.paused || parts.video.ended) play(parts);
    else parts.video.pause();
  }

  function toggleMute(parts) {
    if (!parts || !parts.loaded) return;
    parts.video.muted = !parts.video.muted;
    if (!parts.video.muted) {
      if (!parts.video.volume) parts.video.volume = 0.7;
      var p = parts.video.play();
      if (p && p.catch) p.catch(function () {});
    }
  }

  function toggleFullscreen(parts) {
    if (!parts || !parts.loaded) return;
    var panel = parts.panel;
    var target = panel;
    if (document.fullscreenElement === target || document.webkitFullscreenElement === target) {
      var exit = document.exitFullscreen || document.webkitExitFullscreen;
      if (exit) exit.call(document);
      return;
    }
    var request = target.requestFullscreen || target.webkitRequestFullscreen;
    if (request) {
      var maybe = request.call(target);
      if (maybe && maybe.catch) maybe.catch(function () {});
    } else if (parts.video.webkitEnterFullscreen) {
      // iOS Safari exposes video-only fullscreen instead of element fullscreen.
      parts.video.webkitEnterFullscreen();
    }
  }

  function seekTo(parts, value) {
    if (!parts || !parts.loaded) return;
    var dur = isFinite(parts.video.duration) && parts.video.duration > 0 ? parts.video.duration : parts.duration;
    var next = Math.max(0, Math.min(1, Number(value) / 1000)) * dur;
    if (isFinite(next)) {
      try { parts.video.currentTime = next; } catch (err) {}
    }
  }

  // The custom control bar stays out of the way while the film is playing.
  // It is shown again on pointer movement, touch, keyboard focus, pause or
  // seeking, then tucked away 2 seconds after the last interaction.
  var CONTROLS_HIDE_MS = 2000;

  function revealControls(parts) {
    if (!parts || !parts.panel) return;
    if (parts.controlsTimer) {
      clearTimeout(parts.controlsTimer);
      parts.controlsTimer = 0;
    }
    parts.panel.classList.remove("is-controls-hidden");
  }

  function armControlsHide(parts) {
    if (!parts || !parts.video || !parts.panel) return;
    if (parts.controlsTimer) {
      clearTimeout(parts.controlsTimer);
      parts.controlsTimer = 0;
    }
    if (parts.video.paused || parts.video.ended) return;
    parts.controlsTimer = setTimeout(function () {
      parts.controlsTimer = 0;
      if (!parts.video || parts.video.paused || parts.video.ended) return;
      if (parts.seeking) return;
      var focused = document.activeElement;
      // Keep the bar up for keyboard users, but let a button clicked with
      // the mouse auto-hide again after two seconds.
      if (parts.controls && focused && parts.controls.contains(focused) &&
          focused.matches && focused.matches(":focus-visible")) return;
      parts.panel.classList.add("is-controls-hidden");
    }, CONTROLS_HIDE_MS);
  }

  function nudgeControls(parts) {
    revealControls(parts);
    armControlsHide(parts);
  }

  function configurePanel(parts) {
    if (parts.configured) return;
    parts.configured = true;
    var video = parts.video;
    var panel = parts.panel;

    // Native controls stay off; these flags cover browsers that expose PiP,
    // remote playback, or the download button even without them.
    if (video) {
      try { video.disablePictureInPicture = true; } catch (err) {}
      try { video.disableRemotePlayback = true; } catch (err) {}
      video.setAttribute("controlslist", "nodownload noremoteplayback noplaybackrate");
      video.setAttribute("disablepictureinpicture", "");
      video.setAttribute("disableremoteplayback", "");
      video.controls = false;
    }

    var block = function (event) {
      event.preventDefault();
      return false;
    };
    ["contextmenu", "dragstart", "selectstart", "copy"].forEach(function (name) {
      panel.addEventListener(name, block);
    });
    video.addEventListener("contextmenu", block);
    video.addEventListener("dragstart", block);

    var enterPip = function (event) {
      event.preventDefault();
      try {
        if (document.pictureInPictureElement) document.exitPictureInPicture().catch(function () {});
      } catch (err) {}
    };
    video.addEventListener("enterpictureinpicture", enterPip);

    video.addEventListener("loadedmetadata", function () {
      if (isFinite(video.duration) && video.duration > 0) parts.duration = video.duration;
      paintFrame(parts);
    });
    video.addEventListener("durationchange", function () {
      if (isFinite(video.duration) && video.duration > 0) parts.duration = video.duration;
      paintFrame(parts);
    });
    video.addEventListener("timeupdate", function () {
      if (!parts.seeking) paintFrame(parts);
    });
    video.addEventListener("seeked", function () {
      parts.seeking = false;
      paintFrame(parts);
    });
    video.addEventListener("play", function () {
      parts.panel.classList.remove("is-paused");
      nudgeControls(parts);
      paintFrame(parts);
      if (active === parts.device) {
        setNote(deviceName[parts.device] + " · 正在播放" + versionName[parts.device] + " 4K 60fps 宣传片", parts.device);
      }
    });
    video.addEventListener("playing", function () {
      parts.panel.classList.remove("is-paused");
      nudgeControls(parts);
      paintFrame(parts);
    });
    video.addEventListener("pause", function () {
      parts.panel.classList.add("is-paused");
      revealControls(parts);
      paintFrame(parts);
      if (active === parts.device && !video.ended) {
        setNote(deviceName[parts.device] + " · 已暂停" + versionName[parts.device] + " 4K 60fps 宣传片", parts.device);
      }
    });
    video.addEventListener("waiting", function () {
      parts.panel.classList.add("is-waiting");
      revealControls(parts);
    });
    video.addEventListener("canplay", function () {
      parts.panel.classList.remove("is-waiting");
      nudgeControls(parts);
    });
    video.addEventListener("ended", function () {
      // The loop attribute normally keeps playback going; this is a fallback
      // for engines that ignore loop while autoplay is active.
      if (parts.loaded) {
        try { video.currentTime = 0; } catch (err) {}
        play(parts);
      }
    });
    video.addEventListener("volumechange", function () {
      var muted = video.muted;
      if (parts.mute) {
        parts.mute.setAttribute("aria-label", muted ? "开启声音" : "关闭声音");
        setIcon(parts.mute, muted ? "#i-volume-off" : "#i-volume");
      }
    });
    video.addEventListener("click", function () { togglePlay(parts); });
    panel.addEventListener("pointermove", function () { nudgeControls(parts); }, { passive: true });
    panel.addEventListener("pointerdown", function () { nudgeControls(parts); }, { passive: true });
    panel.addEventListener("touchstart", function () { nudgeControls(parts); }, { passive: true });
    panel.addEventListener("focusin", function () { revealControls(parts); });
    panel.addEventListener("focusout", function () { armControlsHide(parts); });
    video.addEventListener("keydown", function (event) {
      if (event.key === " " || event.key === "Enter") {
        event.preventDefault();
        togglePlay(parts);
      } else if (event.key === "ArrowRight") {
        event.preventDefault();
        try { video.currentTime = Math.min(parts.duration, video.currentTime + 5); } catch (err) {}
      } else if (event.key === "ArrowLeft") {
        event.preventDefault();
        try { video.currentTime = Math.max(0, video.currentTime - 5); } catch (err) {}
      }
    });
    if (parts.bigPlay) {
      parts.bigPlay.addEventListener("click", function () {
        play(parts);
      });
    }
    if (parts.toggle) parts.toggle.addEventListener("click", function () { togglePlay(parts); });
    if (parts.mute) parts.mute.addEventListener("click", function () { toggleMute(parts); });
    if (parts.fullscreen) {
      parts.fullscreen.addEventListener("click", function () { toggleFullscreen(parts); });
    }
    if (parts.controls) {
      parts.controls.addEventListener("click", function () { nudgeControls(parts); });
    }
    if (parts.seek) {
      var finishSeek = function () {
        parts.seeking = false;
        seekTo(parts, parts.seek.value);
        paintFrame(parts);
        nudgeControls(parts);
      };
      parts.seek.addEventListener("pointerdown", function () {
        parts.seeking = true;
        revealControls(parts);
      });
      parts.seek.addEventListener("input", function () {
        parts.seeking = true;
        seekTo(parts, parts.seek.value);
        parts.seek.style.setProperty("--seek", (Number(parts.seek.value) / 10).toFixed(2) + "%");
      });
      parts.seek.addEventListener("change", finishSeek);
      parts.seek.addEventListener("pointerup", finishSeek);
      parts.seek.addEventListener("touchend", finishSeek);
      parts.seek.addEventListener("keyup", finishSeek);
    }
    ["fullscreenchange", "webkitfullscreenchange"].forEach(function (name) {
      document.addEventListener(name, function () {
        if (parts.fullscreen) {
          var fs = document.fullscreenElement || document.webkitFullscreenElement;
          parts.fullscreen.setAttribute("aria-label", fs === panel ? "退出全屏" : "全屏播放");
        }
        nudgeControls(parts);
      });
    });
  }

  function decodeBase64(value) {
    var raw = window.atob(value);
    var bytes = new Uint8Array(raw.length);
    for (var i = 0; i < raw.length; i++) bytes[i] = raw.charCodeAt(i);
    return bytes;
  }

  function looksLikeMp4(bytes) {
    return bytes.length > 12 &&
      bytes[4] === 0x66 && bytes[5] === 0x74 && bytes[6] === 0x79 && bytes[7] === 0x70; // "ftyp"
  }

  async function fetchAndDecode(parts, spec, signal) {
    var key = decodeBase64(spec.key);
    if (!key.length) throw new Error("empty key");
    var keyWords = new Uint32Array(key.buffer, key.byteOffset, key.byteLength / 4);
    var response = await fetch(spec.src, {
      method: "GET",
      credentials: "same-origin",
      cache: "force-cache",
      signal: signal
    });
    if (!response.ok) throw new Error("HTTP " + response.status);
    var expected = Number(spec.bytes) || 0;
    var totalHeader = Number(response.headers.get("content-length")) || 0;
    var total = expected || totalHeader;
    var buffer;
    var received = 0;

    if (response.body && response.body.getReader) {
      if (total > 0) buffer = new Uint8Array(total);
      var reader = response.body.getReader();
      var chunks = [];
      for (;;) {
        var step = await reader.read();
        if (step.done) break;
        var chunk = step.value;
        if (buffer) {
          if (received + chunk.length > buffer.length) {
            try { await reader.cancel(); } catch (err) {}
            throw new Error("size mismatch");
          }
          buffer.set(chunk, received);
        } else {
          chunks.push(chunk);
        }
        received += chunk.length;
        var fraction = total > 0 ? Math.min(1, received / total) : 0;
        if (parts.progress) {
          parts.progress.textContent = total > 0
            ? "正在下载 " + (received / 1048576).toFixed(1) + " / " + (total / 1048576).toFixed(1) + " MB"
            : "正在下载 " + (received / 1048576).toFixed(1) + " MB";
          if (parts.bar) parts.bar.style.width = (fraction * 100).toFixed(1) + "%";
        }
      }
      if (!buffer) {
        buffer = new Uint8Array(received);
        var offset = 0;
        for (var i = 0; i < chunks.length; i++) {
          buffer.set(chunks[i], offset);
          offset += chunks[i].length;
        }
      }
    } else {
      var arrayBuffer = await response.arrayBuffer();
      buffer = new Uint8Array(arrayBuffer);
      received = buffer.length;
      if (parts.progress) {
        parts.progress.textContent = "正在解码 " + (received / 1048576).toFixed(1) + " MB";
        if (parts.bar) parts.bar.style.width = "88%";
      }
    }

    if (!received || (expected && received !== expected)) throw new Error("size mismatch");
    if (parts.progress) parts.progress.textContent = "正在解码并准备播放…";
    if (parts.bar) parts.bar.style.width = "94%";

    // Fast XOR in 32-bit words. Both payloads and keys are multiples of 4096
    // bytes; the tail guard keeps this correct if the format ever changes.
    var fullWords = Math.floor(received / 4);
    if (fullWords && key.length % 4 === 0) {
      var words = new Uint32Array(buffer.buffer, buffer.byteOffset, fullWords);
      for (var w = 0; w < fullWords; w++) words[w] ^= keyWords[w & (keyWords.length - 1)];
    } else {
      for (var b = 0; b < received; b++) buffer[b] ^= key[b & (key.length - 1)];
    }
    for (var tail = fullWords * 4; tail < received; tail++) buffer[tail] ^= key[tail & (key.length - 1)];

    if (!looksLikeMp4(buffer)) throw new Error("not a valid stream");
    var blob = new Blob([buffer], { type: "video/mp4" });
    return URL.createObjectURL(blob);
  }

  function loadDevice(device, retry) {
    var parts = partsFor(device);
    var spec = MEDIA[device];
    if (!parts || !spec) return;
    configurePanel(parts);
    if (parts.receiving) return;
    if (parts.loaded && !retry) return;

    if (embedded) {
      parts.panel.classList.add("is-error");
      if (parts.error) {
        var head = parts.error.querySelector("strong");
        var line = parts.error.querySelector("span");
        if (head) head.textContent = "请前往官网观看宣传片";
        if (line) line.textContent = "宣传片仅限在 qing071548.github.io/FolderLock 本站播放。";
        parts.error.hidden = false;
      }
      setNote(deviceName[device] + " · 宣传片仅支持在官网本站观看", device);
      return;
    }

    if (retry) resetPanel(parts);
    parts.receiving = true;
    parts.controller = typeof AbortController === "function" ? new AbortController() : null;
    setNote(deviceName[device] + " · 正在载入" + versionName[device] + " 4K 60fps 宣传片…", device);
    var myRun = runId;

    fetchAndDecode(parts, spec, parts.controller ? parts.controller.signal : undefined)
      .then(function (objectUrl) {
        if (myRun !== runId || active !== device) {
          URL.revokeObjectURL(objectUrl);
          return;
        }
        parts.objectUrl = objectUrl;
        parts.controller = null;
        parts.receiving = false;
        parts.video.src = objectUrl;
        parts.video.load();
        parts.loaded = true;
        parts.panel.classList.add("is-ready");
        if (parts.bar) parts.bar.style.width = "100%";
        setNote(deviceName[device] + " · 正在播放" + versionName[device] + " 4K 60fps 宣传片", device);
        paintFrame(parts);
        play(parts);
      })
      .catch(function (error) {
        if (myRun !== runId || active !== device) return;
        parts.receiving = false;
        parts.controller = null;
        if (error && error.name === "AbortError") return;
        fail(parts, "请检查网络连接后刷新重试。");
      });
  }

  function switchTo(device, reason) {
    if (device === active) {
      setAspect(device);
      return;
    }
    // A device change invalidates any in-flight decode for the other version.
    runId++;
    for (var key in MEDIA) {
      if (Object.prototype.hasOwnProperty.call(MEDIA, key)) resetPanel(partsFor(key));
    }
    active = device;
    root.setAttribute("data-promo-device", device);
    setAspect(device);
    setNote(deviceName[device] + " · 正在载入" + versionName[device] + " 4K 60fps 宣传片…", device);
    loadDevice(device, false);
  }

  function onViewportMaybeChanged() {
    var next = detectDevice();
    if (next !== active) {
      window.clearTimeout(switchTimer);
      switchTimer = window.setTimeout(function () { switchTo(detectDevice(), "resize"); }, 160);
    }
  }

  // Make per-panel initial strings available to the reset routine before
  // anything can interrupt a load.
  var seed = partsFor("desktop");
  var seedMobile = partsFor("mobile");
  if (seed && seed.progress) seed.initialProgress = seed.progress.textContent;
  if (seedMobile && seedMobile.progress) seedMobile.initialProgress = seedMobile.progress.textContent;
  configurePanel(seed);
  configurePanel(seedMobile);

  // Boot: resolve the viewport here, show exactly one build, and start only
  // that build's download. Nothing for the other device is requested.
  active = null;
  switchTo(detectDevice(), "boot");

  window.addEventListener("resize", onViewportMaybeChanged, { passive: true });
  window.addEventListener("orientationchange", onViewportMaybeChanged, { passive: true });
  if (window.matchMedia) {
    var mq = window.matchMedia("(max-width: 760px), (max-width: 1024px) and (pointer: coarse)");
    if (mq.addEventListener) mq.addEventListener("change", onViewportMaybeChanged);
    else if (mq.addListener) mq.addListener(onViewportMaybeChanged);
  }
})();
