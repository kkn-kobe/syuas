const allowedElements = new Set(`a abbr b blockquote br caption cite code col colgroup dd del details div dl dt em figcaption figure
h1 h2 h3 h4 h5 h6 hr i img kbd li mark ol p pre q s samp small span strong sub summary sup table tbody td th thead tfoot tr u ul var`.split(/\s+/));
const allowedAttributes = new Set(['alt', 'aria-hidden', 'aria-label', 'class', 'colspan', 'data-lang', 'height', 'id', 'open',
  'reversed', 'role', 'rowspan', 'scope', 'span', 'start', 'style', 'title', 'width']);
const imageTypes = 'png|jpeg|gif|svg\\+xml|webp|bmp';
const embeddedImage = new RegExp(`^data:image/(?:${imageTypes})[;,]`, 'i');
const imageType = new RegExp(`^image/(?:${imageTypes})$`, 'i');

export function readExportResource(uri, resourceBase) {
  const address = new URL(uri, `${resourceBase}/`);
  if (address.origin !== resourceBase || address.username || address.password)
    throw new Error('文書フォルダー内の相対参照のみ読み込めます。');
  // URL parsing removes parent segments before WebView2 can check the path.
  const path = (uri.startsWith(`${resourceBase}/`) ? uri.slice(resourceBase.length + 1) : uri).split(/[?#]/, 1)[0];
  let depth = 0;
  for (const segment of decodeURIComponent(path).split(/[/\\]/)) {
    if (segment === '..') {
      depth--;
      if (depth < 0) throw new Error('文書フォルダーの外は参照できません。');
    } else if (segment && segment !== '.') depth++;
  }
  return fetch(address, { cache: 'no-store', credentials: 'omit', redirect: 'error' });
}

async function embedImage(source, resourceBase) {
  let embedded = source;
  if (!embeddedImage.test(source)) {
    if (!source || /^(?:[a-z][a-z0-9+.-]*:|[/\\])/i.test(source)) throw new Error('未対応の画像参照です。');
    const response = await readExportResource(source, resourceBase);
    if (!response.ok) throw new Error('画像を読み込めません。');
    const blob = await response.blob();
    if (!imageType.test(blob.type)) throw new Error('対応していない画像形式です。');
    embedded = await new Promise((resolve, reject) => {
      const reader = new FileReader();
      reader.onload = () => resolve(reader.result);
      reader.onerror = () => reject(new Error('画像を埋め込めません。'));
      reader.readAsDataURL(blob);
    });
  }
  const image = new Image();
  image.src = embedded;
  await image.decode();
  return embedded;
}

function keepLink(link, target) {
  if (target?.startsWith('#')) { link.setAttribute('href', target); return; }
  if (!/^(?:https?:\/\/|mailto:)/i.test(target ?? '')) return;
  try {
    if (new URL(target).hostname.endsWith('.syuas.local')) return;
    link.setAttribute('href', target);
    link.setAttribute('rel', 'noopener noreferrer');
  } catch { /* Leave invalid links as text. */ }
}

export async function buildStandaloneHtml(html, css, request, issues) {
  // Templates keep the incoming markup inert while we rebuild its attributes.
  const template = document.createElement('template');
  template.innerHTML = html;
  const images = new Map();
  for (const element of template.content.querySelectorAll('*')) {
    if (!template.content.contains(element)) continue;
    const tag = element.localName;
    if (element.namespaceURI !== 'http://www.w3.org/1999/xhtml' || !allowedElements.has(tag)) {
      if (['audio', 'video', 'iframe', 'object', 'embed', 'svg'].includes(tag))
        issues.push(`書き出しに対応していない要素です（${tag}）。`);
      element.remove();
      continue;
    }
    const href = element.getAttribute('href');
    const source = element.getAttribute('src')?.trim() ?? '';
    for (const { name } of Array.from(element.attributes)) {
      if (!allowedAttributes.has(name)) element.removeAttribute(name);
    }
    if (tag === 'a') keepLink(element, href);
    if (tag !== 'img') continue;
    try {
      if (!images.has(source)) images.set(source, embedImage(source, request.resourceBase));
      element.setAttribute('src', await images.get(source));
    } catch (error) {
      const label = source.startsWith('data:') ? element.alt : source;
      issues.push(`画像「${label.slice(0, 200)}」を埋め込めません。${error.message ?? ''}`);
    }
  }

  if (issues.length) return { issues: [...new Set(issues)] };
  const title = document.createElement('div');
  title.textContent = template.content.querySelector('h1')?.textContent || request.title;
  return { issues: [], html: `<!doctype html>
<html lang="ja"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
<meta name="referrer" content="no-referrer">
<title>${title.innerHTML}</title><style>${css}</style></head><body>
${template.innerHTML}
</body></html>\n` };
}
