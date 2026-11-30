import { convert, HttpCacheManager, MemoryLogger, LoggerManager } from './asciidoctor.js';
import { createMermaidPreview } from './mermaid-preview.js';
import { buildStandaloneHtml, readExportResource } from './html-export.js';

const frame = document.getElementById('preview');
let latestVersion = 0;
let queue = Promise.resolve();
let scrollPosition = { left: 0, top: 0 };
let canCaptureScroll = false;
const send = message => window.chrome?.webview?.postMessage(message);
const css = `body{font:15px/1.65 "Segoe UI","Yu Gothic UI",sans-serif;color:#253247;margin:24px;overflow-wrap:anywhere}
h1,h2,h3,h4,h5,h6{line-height:1.3;color:#174a8b;margin:1.4em 0 .6em}h1{font-size:28px}h2{font-size:23px;border-bottom:1px solid #dce3ec;padding-bottom:8px}
a{color:#185fa9}pre{padding:16px;background:#edf2f8;overflow:auto}code{font-family:Consolas,monospace}img{max-width:100%;height:auto}
table{border-collapse:collapse;width:100%;margin:16px 0}td,th{border:1px solid #cbd5e1;padding:8px;text-align:left}th{background:#e9eff7}
td p{margin:0}.admonitionblock td.icon{width:80px;font-weight:bold}.admonitionblock{background:#f2f6fb}blockquote{border-left:4px solid #cbd5e1;padding-left:16px}
.title{font-weight:600;color:#536579}hr{border:0;border-top:1px solid #dce3ec}
.syuas-mermaid{margin:16px 0;overflow:auto}.mermaid-diagram{display:block;max-width:100%;height:auto}.mermaid-error{padding:12px;border-left:4px solid #b42318;background:#fff1ef;color:#8b1b13;white-space:pre-wrap}
.mermaid-source-button{margin-top:8px;padding:4px 10px;color:#174a8b;background:white;border:1px solid #7393bc;border-radius:3px;cursor:pointer;font:inherit}`;

async function convertDocument(request, isCurrent, forExport = false) {
  const logger = new MemoryLogger();
  LoggerManager.setLogger(logger);
  const diagrams = createMermaidPreview(request.source, request.canNavigateSource);
  const converted = await convert(request.source, {
    safe: request.saved || forExport ? 'server' : 'secure', backend: 'html5', standalone: false,
    sourcemap: request.canNavigateSource,
    extension_registry: diagrams.registry,
    base_dir: request.resourceBase,
    attributes: {
      showtitle: true, 'max-include-depth': 10, 'webfonts!': '', 'source-highlighter!': '',
      // The export cache restricts include reads to this request's local origin.
      ...(forExport && { 'allow-uri-read': '', 'cache-uri': '', 'data-uri!': '' })
    }
  });
  const result = await diagrams.finish(converted, isCurrent);
  return { ...result, log: logger.getMessages() };
}

window.exportHtml = request => {
  queue = queue.catch(() => {}).then(async () => {
    let result;
    const previousCache = HttpCacheManager.getCache();
    HttpCacheManager.setCache({ read: uri => readExportResource(uri, request.resourceBase) });
    try {
      const { html, messages, log } = await convertDocument(request, () => true, true);
      const issues = log.filter(entry => ['WARN', 'ERROR', 'FATAL', 'UNKNOWN'].includes(entry.getSeverity()))
        .map(entry => entry.getText().replaceAll(`${request.resourceBase}/`, ''));
      result = await buildStandaloneHtml(html, css, request, [...issues, ...messages]);
    } catch (error) {
      result = { issues: [String(error.message ?? error)] };
    } finally {
      HttpCacheManager.setCache(previousCache);
    }
    send({ type: 'exported', id: request.id, ...result });
  });
};

window.preparePreview = version => {
  latestVersion = version;
  scrollPosition = { left: 0, top: 0 };
  canCaptureScroll = false;
  frame.style.visibility = 'hidden';
};

window.renderPreview = request => {
  latestVersion = request.version;
  queue = queue.catch(() => {}).then(async () => {
    if (request.version !== latestVersion) return;
    try {
      const { html, messages: diagramMessages, sourceTargets, log } =
        await convertDocument(request, () => request.version === latestVersion);
      if (request.version !== latestVersion) return;
      // Capture immediately before replacement, including scrolling during conversion.
      // Keep this position if a newer request supersedes the pending frame load.
      if (canCaptureScroll) {
        scrollPosition = { left: frame.contentWindow.scrollX, top: frame.contentWindow.scrollY };
      }
      canCaptureScroll = false;
      const loaded = new Promise(resolve => frame.addEventListener('load', resolve, { once: true }));
      frame.srcdoc = `<!doctype html><html lang="ja"><head><meta charset="utf-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src ${request.resourceBase} data:; style-src 'unsafe-inline'; base-uri ${request.resourceBase}; form-action 'none';">
<base href="${request.resourceBase}/"><style>${css}</style></head><body>${html}</body></html>`;
      await loaded;
      if (request.version !== latestVersion) return;
      addSourceButtons(frame.contentDocument, sourceTargets, request.version);
      // The frame load includes images (also the generated Mermaid SVG images).
      frame.contentWindow.scrollTo({ ...scrollPosition, behavior: 'instant' });
      canCaptureScroll = true;
      frame.style.visibility = 'visible';
      const messages = [...log.map(entry => entry.getText()), ...diagramMessages].join('\n');
      send({ type: 'rendered', version: request.version, message: messages });
    } catch (error) {
      if (request.version === latestVersion) send({ type: 'error', version: request.version, message: String(error.message ?? error) });
    }
  });
};

function addSourceButtons(doc, targets, version) {
  // Only generated diagnostics get callbacks. The document cannot provide
  // a file path or a navigation command through its own HTML.
  for (const { id, line } of targets) {
    const error = doc?.getElementById(id);
    if (!error?.classList.contains('mermaid-error')) continue;
    const button = doc.createElement('button');
    button.type = 'button';
    button.className = 'mermaid-source-button';
    button.textContent = 'ソースへ移動';
    button.setAttribute('aria-label', `ソースへ移動（${line} 行目）`);
    button.addEventListener('click', () => {
      if (version === latestVersion) send({ type: 'navigateSource', version, line });
    });
    error.append(button);
  }
}

frame.addEventListener('load', () => {
  const doc = frame.contentDocument;
  if (!doc) return;
  doc.addEventListener('click', event => {
    const link = event.target.closest?.('a');
    if (!link) return;
    event.preventDefault();
    const href = link.getAttribute('href');
    if (href?.startsWith('#')) {
      try { doc.getElementById(decodeURIComponent(href.slice(1)))?.scrollIntoView(); } catch { /* Invalid fragment. */ }
    }
  });
});
send({ type: 'ready' });

