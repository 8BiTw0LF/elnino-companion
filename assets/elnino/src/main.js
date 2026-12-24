//#region Errors
window.onerror = function (message, source, line, column, error) {
  let msg = message;

  if (error && error.stack) {
    msg += `\n${error.stack}`;
  } else {
    msg += `\n@${source}:${line}:${column}`;
  }

  logger.error(msg);
  return true;
};

window.onunhandledrejection = function (event) {
  const err = event.reason;

  let msg = err && err.message ? err.message : String(err);

  if (err && err.stack) {
    msg += `\n${err.stack}`;
  }

  logger.error(msg);
};
//#endregion

//#region Loader
const LOAD_TIMEOUT_MS = 15000;
const PAYLOAD_MANAGER_URL = 'http://127.0.0.1:8084/';

async function payload_manager_is_running() {
  try {
    // Payload Manager exposes a normal HTTP dashboard on 8084. A no-cors
    // request lets us distinguish a live local service from connection refusal
    // without reading cross-origin response data or touching elfldr:9021.
    await Promise.race([
      fetch(PAYLOAD_MANAGER_URL, { mode: 'no-cors', cache: 'no-store' }),
      new Promise((resolve, reject) => setTimeout(() => reject(new Error('probe timeout')), 1200)),
    ]);
    return true;
  } catch (ignore) {
    return false;
  }
}

function load_script(src) {
  return new Promise((resolve, reject) => {
    const script = document.createElement('script');
    const timer = setTimeout(() => {
      cleanup();
      reject(new Error(`Timeout loading script: ${src}`));
    }, LOAD_TIMEOUT_MS);

    function cleanup() {
      clearTimeout(timer);
      script.onload = null;
      script.onerror = null;
      script.remove();
    }

    // These files are individually listed in AppCache. Do not add a cache
    // buster: offline PS5 launches must request the exact manifest URL.
    script.src = src;
    script.onload = () => {
      cleanup();
      resolve();
    };
    script.onerror = () => {
      cleanup();
      reject(new Error(`Failed to load script: ${src}`));
    };

    document.head.appendChild(script);
  });
}
//#endregion

//#region Bootstrap
async function main() {
  await load_script('src/core.js');
  logger.init();

  if (await payload_manager_is_running()) {
    logger.info('PS5 is already jailbroken: Payload Manager is already running on port 8084.');
    show_already_jailbroken();
    return;
  }

  const auto_load_payload_manager = /(?:\?|&)auto=pldmgr\b/.test(window.location.search);
  // The new auto mode uses the browser HTTP handoff after success. It must not
  // activate the old native preflight guard in the boot script.
  window.__ELNINO_LOAD_PAYLOAD_MANAGER = false;

  version.init();

  await load_script('src/firmware/supported.js');

  if (version.console !== 5) throw new Error(`Unsupported console ${version.console}`);

  // Autodetect firmware, show it under the brand, and gate on the supported list.
  const fw_supported =
    typeof SUPPORTED_FIRMWARES !== 'undefined' && SUPPORTED_FIRMWARES.indexOf(FW_VERSION) !== -1;
  show_firmware(FW_VERSION, fw_supported);

  if (!fw_supported) {
    const list =
      typeof SUPPORTED_FIRMWARES !== 'undefined' ? SUPPORTED_FIRMWARES.join(', ') : '(none)';
    logger.info(`Firmware ${FW_VERSION} is not supported by ElNino.`);
    logger.info(`Supported firmwares: ${list}.`);
    set_status('Unsupported firmware');
    return;
  }

  logger.info(`Detected PS5 firmware ${FW_VERSION} — supported.`);

  await load_script(`src/firmware/offsets/${FW_VERSION}.js`);
  if (typeof OFFSETS === 'undefined' || OFFSETS.firmware !== FW_VERSION) {
    throw new Error(`Offsets do not match firmware ${FW_VERSION}`);
  }
  if (OFFSETS.calibrated === false) {
    logger.info(`offsets: placeholder values for ${FW_VERSION}`);
  }
  await load_script(`src/firmware/calibration/${FW_VERSION}.js`);
  if (typeof GEOMETRY === 'undefined' || GEOMETRY.firmware !== FW_VERSION) {
    throw new Error(`Calibration does not match firmware ${FW_VERSION}`);
  }
  if (!GEOMETRY.calibrated) {
    logger.info(`geometry: placeholder values for ${FW_VERSION}`);
  }
  await load_script('src/firmware/impl.js');
  await load_script('src/webkit/arw.js');
  const bootScript = /(?:\?|&)(?:full|debug|slow)=1\b/.test(window.location.search)
 ? 'src/native/boot.original.js'
 : 'src/native/boot.fast.js';
 await load_script(bootScript);
  await load_script('src/native/rop.js');
  await load_script('src/native/call.js');
  await load_script('src/native/arena.js');
  await load_script('src/userland.js');
  await load_script('src/webkit/fontranges-entry.js');

  const result = await fontranges_main();

  if (!result.ok) {
    logger.error(`verdict: ${result.verdict}`);
    return;
  }

  show_success();
  logger.info(`pid = ${result.verdict}`);

  // Only the landing page's combined launcher enables this automatic handoff.
  // ElNino itself has no secondary Payload Manager button.
  if (auto_load_payload_manager) {
    await show_handoff_countdown(3);
    await load_script('src/post-jailbreak.js');
    logger.info('Loading Payload Manager through the local elfldr handoff...');
    await post_jailbreak_handoff();
  }
}
//#endregion

//#region Firmware UI
// Shows the autodetected firmware under the brand line and colours it by support.
function show_firmware(fw, supported) {
  try {
    const el = document.getElementById('fw-detect');
    if (!el) return;
    el.textContent = `PS5 firmware ${fw} — ${supported ? 'supported' : 'not supported'}`;
    el.classList.remove('fw-ok', 'fw-bad');
    el.classList.add(supported ? 'fw-ok' : 'fw-bad');
    el.hidden = false;
  } catch (ignore) {}
}

// Updates the console status pill (e.g. "Ready" -> "Unsupported firmware").
function set_status(text) {
  try {
    const t = document.getElementById('status-text');
    if (t) t.textContent = text;
  } catch (ignore) {}
}

// Shown once when the chain succeeds: a success banner at the bottom (the green
// twin of the red restart banner) telling the user the jailbreak is done.
function show_success() {
  try {
    const el = document.getElementById('success-banner');
    if (el) {
      el.innerHTML =
        '\uD83C\uDFC4 <strong>Jailbreak complete!</strong> ElNino rode the wave all the way in &mdash; your PS5 is yours now. Go have some fun. \uD83E\uDD19';
      el.hidden = false;
    }
    set_status('Jailbroken');
  } catch (ignore) {}
}

// Appended into the success banner, next to the success message, to count
// down out loud before the automatic Payload Manager handoff actually runs.
function show_handoff_countdown(seconds) {
  return new Promise((resolve) => {
    try {
      const el = document.getElementById('success-banner');
      if (!el) {
        resolve();
        return;
      }
      const span = document.createElement('span');
      span.id = 'handoff-countdown';
      el.appendChild(span);
      let remaining = seconds;
      const tick = () => {
        if (remaining <= 0) {
          resolve();
          return;
        }
        span.textContent = ` Loading Payload Manager in ${remaining}...`;
        remaining -= 1;
        setTimeout(tick, 1000);
      };
      tick();
    } catch (ignore) {
      resolve();
    }
  });
}

function show_already_jailbroken() {
  try {
    const el = document.getElementById('success-banner');
    if (el) {
      el.innerHTML =
        '\u2705 <strong>PS5 is already jailbroken.</strong> Payload Manager is already running on port 8084.';
      el.hidden = false;
    }
    set_status('Already jailbroken');
  } catch (ignore) {}
}
//#endregion

main().catch((error) => logger.error((error && error.stack) || error));
