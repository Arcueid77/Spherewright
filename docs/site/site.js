'use strict';

const one = selector => document.querySelector(selector);
const all = selector => [...document.querySelectorAll(selector)];
const root = document.documentElement;
const language = one('#language');
const storageKey = 'spherewright.language';
const valid = value => ['en', 'zh'].includes(value);
const override = new URL(location.href).searchParams.get('lang');
let preference;
try { preference = localStorage.getItem(storageKey); } catch { /* Storage is optional. */ }
let mode = valid(override) ? override : valid(preference) ? preference : 'auto';
let zh;

// Keep one set of controls so tabs, disclosures and keyboard focus survive translation.
const translations = [];
for (const attr of ['text', 'aria-label', 'href', 'alt', 'src', 'content']) {
  const key = { text: 'data-zh', 'aria-label': 'data-zh-label' }[attr] || 'data-zh-' + attr;
  for (const el of all('[' + key + ']')) {
    const english = attr === 'text' ? el.textContent : el.getAttribute(attr);
    translations.push(() => {
      const value = zh ? el.getAttribute(key) : english;
      if (attr === 'text') el.textContent = value;
      else el.setAttribute(attr, value);
    });
  }
}
for (const link of all('a[data-doc]')) {
  const english = link.href;
  translations.push(() => { link.href = zh ? english.replace(/\.md$/, '.zh-CN.md') : english; });
}

function translate() {
  zh = mode === 'zh' || (mode === 'auto' && /^zh(?:-|$)/i.test(navigator.language || 'en'));
  root.lang = zh ? 'zh-CN' : 'en';
  language.value = mode;
  one('#language-name').textContent = zh ? '中文' : 'EN';
  translations.forEach(apply => apply());
  one('#feedback').textContent = '';
}
translate();
root.classList.add('js');
language.addEventListener('change', () => {
  mode = language.value;
  const url = new URL(location.href);
  url.searchParams.delete('lang');
  try {
    if (mode === 'auto') localStorage.removeItem(storageKey);
    else localStorage.setItem(storageKey, mode);
  } catch {
    if (mode !== 'auto') url.searchParams.set('lang', mode);
  }
  history.replaceState(null, '', url);
  translate();
});
window.addEventListener('languagechange', () => { if (mode === 'auto') translate(); });

const menu = one('.menu');
const links = one('#links');
function setMenu(open) {
  menu.setAttribute('aria-expanded', String(open));
  links.classList.toggle('open', open);
}
menu.addEventListener('click', () => {
  const open = !links.classList.contains('open');
  setMenu(open);
  if (open) links.querySelector('a').focus({ preventScroll: true });
});
document.addEventListener('click', event => {
  if (!menu.contains(event.target)) setMenu(false);
});
document.addEventListener('focusin', event => {
  if (!links.contains(event.target) && !menu.contains(event.target)) setMenu(false);
});
document.addEventListener('keydown', event => {
  if (event.key === 'Escape' && links.classList.contains('open')) {
    setMenu(false);
    menu.focus();
  }
});
matchMedia('(max-width: 940px)').addEventListener('change', () => setMenu(false));

const tabs = all('[role="tab"]');
function selectTab(active) {
  tabs.forEach(tab => {
    const selected = tab === active;
    tab.tabIndex = selected ? 0 : -1;
    tab.setAttribute('aria-selected', String(selected));
    const panel = document.getElementById(tab.getAttribute('aria-controls'));
    panel.hidden = !selected;
    panel.setAttribute('role', 'tabpanel');
    panel.setAttribute('aria-labelledby', tab.id);
  });
}
selectTab(tabs[0]);
tabs.forEach((tab, index) => {
  tab.addEventListener('click', () => selectTab(tab));
  tab.addEventListener('keydown', event => {
    const row = matchMedia('(max-width: 760px)').matches ? 2 : 1;
    const target = {
      ArrowRight: index + 1, ArrowLeft: index - 1, ArrowDown: index + row,
      ArrowUp: index - row, Home: 0, End: tabs.length - 1
    }[event.key];
    if (target === undefined) return;
    event.preventDefault();
    const next = tabs[(target + tabs.length) % tabs.length];
    selectTab(next);
    next.focus();
  });
});

const feedback = one('#feedback');
let timeout;
for (const button of all('.copy')) {
  button.addEventListener('click', async () => {
    const source = button.parentElement.querySelector('code, .example span');
    clearTimeout(timeout);
    all('.done').forEach(item => item.classList.remove('done'));
    try {
      await navigator.clipboard.writeText(source.textContent);
      button.classList.add('done');
      feedback.textContent = zh ? '已复制' : 'Copied';
    } catch {
      const range = document.createRange();
      range.selectNodeContents(source);
      const selection = window.getSelection();
      selection.removeAllRanges();
      selection.addRange(range);
      feedback.textContent = zh ? '已选中文本，请手动复制' : 'Text selected. Copy it manually.';
    }
    timeout = setTimeout(() => {
      feedback.textContent = '';
      button.classList.remove('done');
    }, 2200);
  });
}

const viewer = one('dialog');
const viewport = one('#viewport');
const full = one('#full');
let origin, scale, aspect;
function zoom(value) {
  const x = (viewport.scrollLeft + viewport.clientWidth / 2) / viewport.scrollWidth;
  const y = (viewport.scrollTop + viewport.clientHeight / 2) / viewport.scrollHeight;
  scale = Math.max(1, Math.min(4, value));
  const fit = Math.min(viewport.clientWidth, parseFloat(getComputedStyle(viewport).maxHeight) * aspect);
  full.style.width = fit * scale + 'px';
  full.style.cursor = scale === 1 ? 'zoom-in' : 'zoom-out';
  viewport.scrollLeft = x * viewport.scrollWidth - viewport.clientWidth / 2;
  viewport.scrollTop = y * viewport.scrollHeight - viewport.clientHeight / 2;
  one('#out').disabled = scale <= 1;
  one('#in').disabled = scale >= 4;
}
for (const preview of all('.preview')) {
  preview.addEventListener('click', event => {
    if (!viewer.showModal || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
    event.preventDefault();
    origin = preview;
    const img = preview.querySelector('img');
    one('#viewer-title').textContent = preview.nextElementSibling.firstElementChild.textContent;
    full.src = img.src;
    full.alt = img.alt;
    aspect = Number(img.getAttribute('width')) / Number(img.getAttribute('height'));
    full.style.aspectRatio = String(aspect);
    viewer.showModal();
    zoom(1);
  });
}
one('#close').onclick = () => viewer.close();
one('#in').onclick = () => zoom(scale + 1);
one('#out').onclick = () => zoom(scale - 1);
full.onclick = () => zoom(scale === 1 ? 2 : 1);
viewer.addEventListener('click', event => { if (event.target === viewer) viewer.close(); });
viewer.addEventListener('close', () => origin.focus({ preventScroll: true }));
window.addEventListener('resize', () => { if (viewer.open) zoom(scale); });
