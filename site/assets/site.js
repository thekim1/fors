// Theme switch, mobile menu, tabs, copy buttons and search. The site works without it, except the switches and search.
(() => {
  const root = document.documentElement
  const store = (k, v) => { try { v === undefined ? (v = localStorage.getItem(k)) : localStorage.setItem(k, v) } catch { v = null } return v }

  // Theme
  const themeButtons = document.querySelectorAll('[data-theme-set]')
  const showTheme = () => themeButtons.forEach(b => b.setAttribute('aria-pressed', String(b.dataset.themeSet === root.dataset.theme)))
  themeButtons.forEach(b => b.addEventListener('click', () => { root.dataset.theme = b.dataset.themeSet; store('fors-site-theme', b.dataset.themeSet); showTheme() }))
  showTheme()

  // Mobile menu: closes with Esc (focus back on the button), a tap outside it, or by following a link.
  const menu = document.querySelector('.menu-btn'), mnav = document.getElementById('mnav')
  const setMenu = open => {
    menu.setAttribute('aria-expanded', String(open))
    mnav.hidden = !open
    menu.querySelector('.ms').textContent = open ? 'close' : 'menu'
  }
  menu?.addEventListener('click', () => setMenu(menu.getAttribute('aria-expanded') !== 'true'))
  document.addEventListener('keydown', e => {
    if (e.key !== 'Escape') return
    if (menu && !mnav.hidden) { setMenu(false); menu.focus() }
    const open = document.querySelector('details.doc-menu[open], details.toc-inline[open]')
    if (open && open.contains(document.activeElement)) { open.open = false; open.querySelector('summary').focus() }
  })
  document.addEventListener('click', e => { if (menu && !mnav.hidden && !e.target.closest('.top')) setMenu(false) })
  // Following a link to a heading on the same page closes "On this page".
  document.querySelectorAll('.toc-inline a').forEach(a => a.addEventListener('click', () => { a.closest('details').open = false }))

  // Tabs (WAI-ARIA tabs pattern, automatic activation)
  document.querySelectorAll('[data-tabs]').forEach(group => {
    const tabs = [...group.querySelectorAll('[role="tab"]')].filter(t => t.closest('[data-tabs]') === group)
    const select = (tab, focus) => {
      tabs.forEach(t => {
        const on = t === tab
        t.setAttribute('aria-selected', String(on))
        t.tabIndex = on ? 0 : -1
        document.getElementById(t.getAttribute('aria-controls')).hidden = !on
      })
      if (focus) tab.focus()
      if (tab.dataset.hash) history.replaceState(null, '', '#' + tab.dataset.hash)
    }
    tabs.forEach((t, i) => {
      t.addEventListener('click', () => select(t))
      t.addEventListener('keydown', e => {
        const n = { ArrowRight: 1, ArrowDown: 1, ArrowLeft: -1, ArrowUp: -1 }[e.key]
        if (n) { e.preventDefault(); select(tabs[(i + n + tabs.length) % tabs.length], true) }
        if (e.key === 'Home') { e.preventDefault(); select(tabs[0], true) }
        if (e.key === 'End') { e.preventDefault(); select(tabs[tabs.length - 1], true) }
      })
    })
    const fromHash = tabs.find(t => t.dataset.hash && '#' + t.dataset.hash === location.hash)
    if (fromHash) select(fromHash)
  })

  // Copy
  const region = document.querySelector('.toast-region')
  let timer
  const copied = (button, text) => {
    navigator.clipboard?.writeText(text).catch(() => {})
    const icon = button.querySelector('.ms'), label = button.querySelector('span:last-child')
    icon.textContent = 'check'; label.textContent = 'Copied'
    region.innerHTML = '<div class="toast">Copied to clipboard</div>'
    clearTimeout(timer)
    timer = setTimeout(() => { icon.textContent = 'content_copy'; label.textContent = 'Copy'; region.innerHTML = '' }, 2200)
  }
  document.querySelectorAll('[data-copy]').forEach(b => b.addEventListener('click', () => copied(b, b.closest('.code').querySelector('pre').innerText)))
  document.querySelectorAll('[data-copy-active]').forEach(b => b.addEventListener('click', () => copied(b, b.closest('[data-tabs]').querySelector('[role="tabpanel"]:not([hidden])').innerText)))

  // Search: every section of the documentation, from an index that is loaded the first time.
  const dialog = document.querySelector('[data-search]')
  const input = dialog.querySelector('input'), results = dialog.querySelector('.search-results'), status = dialog.querySelector('.search-status')
  let index
  const load = () => index ??= fetch(dialog.dataset.index).then(r => { if (!r.ok) throw new Error(r.status); return r.json() })
    .then(all => all.map(e => ({ ...e, lp: e.p.toLowerCase(), lh: e.h.toLowerCase(), lt: e.t.toLowerCase() })))
  // Up to five hits; one inside a word ("up" in "setup") counts little.
  const count = (text, term) => { let n = 0, i = -1, seen = 0; while (seen < 5 && (i = text.indexOf(term, i + 1)) >= 0) { seen++; n += i === 0 || !/[\p{L}\p{N}]/u.test(text[i - 1]) ? 1 : .1 } return n }
  const score = (e, terms, phrase) => {
    let s = 0
    for (const term of terms) {
      const hit = Math.min(1, count(e.lh, term)) * 24 + Math.min(1, count(e.lp, term)) * (e.h ? 8 : 30) + count(e.lt, term) * 2
      if (!hit) return 0
      s += hit
    }
    if (terms.length > 1) s += (e.lh.includes(phrase) ? 30 : 0) + (e.lt.includes(phrase) ? 12 : 0)
    return e.low ? s / 3 : s
  }
  const marked = (el, text, terms) => { // text only, never HTML from the index
    const re = new RegExp(`(${terms.map(t => t.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')).join('|')})`, 'gi')
    text.split(re).forEach((part, i) => { if (i % 2) { const m = document.createElement('mark'); m.textContent = part; el.append(m) } else el.append(part) })
    return el
  }
  const span = cls => { const s = document.createElement('span'); s.className = cls; return s }
  const search = async () => {
    const phrase = input.value.trim().toLowerCase(), terms = [...new Set(phrase.split(/\s+/))].filter(t => t.length > 1)
    if (!terms.length) { results.replaceChildren(); status.textContent = 'Type at least two letters.'; return }
    let all
    try { all = await load() } catch { index = undefined; status.textContent = 'The search index could not be loaded. Check the connection and type again.'; return }
    if (phrase !== input.value.trim().toLowerCase()) return
    const perPage = new Map()
    const hits = all.map(e => [score(e, terms, phrase), e]).filter(([s]) => s).sort((a, b) => b[0] - a[0])
      .filter(([, e]) => { const n = perPage.get(e.p) ?? 0; perPage.set(e.p, n + 1); return n < 4 }).slice(0, 20)
    status.textContent = hits.length ? `${hits.length === 20 ? 'The 20 best' : hits.length} result${hits.length === 1 ? '' : 's'}` : `Nothing found for “${input.value.trim()}”.`
    results.replaceChildren(...hits.map(([, e]) => {
      const li = document.createElement('li'), a = document.createElement('a')
      a.href = e.u
      const t = marked(span('t'), e.h || e.p, terms)
      if (e.h) { const p = span('p'); p.textContent = ` · ${e.p}`; t.append(p) }
      const at = Math.max(0, Math.min(...terms.map(x => e.lt.indexOf(x)).filter(i => i >= 0), Infinity))
      const from = Number.isFinite(at) ? Math.max(0, at - 50) : 0
      const start = from ? e.t.indexOf(' ', from) + 1 : 0
      const x = marked(span('x'), (start ? '… ' : '') + e.t.slice(start, start + 150).trim() + (e.t.length > start + 150 ? ' …' : ''), terms)
      a.append(t); if (e.t) a.append(x)
      li.append(a)
      return li
    }))
    results.scrollTop = 0
  }
  const openSearch = () => { if (dialog.open) return; if (menu && !mnav.hidden) setMenu(false); dialog.showModal(); input.select(); load().catch(() => { index = undefined }); search() }
  document.querySelectorAll('[data-search-open]').forEach(b => { b.hidden = false; b.addEventListener('click', openSearch) })
  if (/Mac|iPhone|iPad/.test(navigator.platform)) document.querySelectorAll('[data-search-open] kbd').forEach(k => { k.textContent = '⌘ K' })
  input.addEventListener('input', search)
  dialog.addEventListener('click', e => { if (e.target === dialog || e.target.closest('[data-search-close], a')) dialog.close() })
  dialog.addEventListener('keydown', e => {
    const links = [...results.querySelectorAll('a')], at = links.indexOf(document.activeElement)
    if (e.key === 'Enter' && document.activeElement === input && links.length) { e.preventDefault(); links[0].click() }
    if (e.key !== 'ArrowDown' && e.key !== 'ArrowUp') return
    e.preventDefault();
    (e.key === 'ArrowDown' ? links[Math.min(at + 1, links.length - 1)] : at > 0 ? links[at - 1] : input)?.focus()
  })
  document.addEventListener('keydown', e => {
    if ((e.ctrlKey || e.metaKey) && !e.shiftKey && !e.altKey && e.key.toLowerCase() === 'k') { e.preventDefault(); openSearch() }
  })

  // A table that is too wide scrolls inside its card: then the keyboard can reach and scroll it too.
  const cards = document.querySelectorAll('.table-card')
  const more = c => c.classList.toggle('scrolls-on', c.scrollLeft + c.clientWidth < c.scrollWidth - 1)
  cards.forEach(c => c.addEventListener('scroll', () => more(c), { passive: true }))
  const reach = (c, i) => {
    const wide = c.scrollWidth > c.clientWidth + 1 && getComputedStyle(c).overflowX !== 'visible'
    if (wide) more(c); else c.classList.remove('scrolls-on')
    if (wide) { c.tabIndex = 0; c.setAttribute('role', 'region'); c.setAttribute('aria-label', `Table ${i + 1}, scrolls sideways`) } else { c.removeAttribute('tabindex'); c.removeAttribute('role'); c.removeAttribute('aria-label') }
  }
  // Measured again when the card or the table changes size: the window, or the fonts when they have loaded.
  cards.forEach((c, i) => { const ro = new ResizeObserver(() => reach(c, i)); ro.observe(c); ro.observe(c.firstElementChild) })

  // Docs: highlight the current section.
  const tocLinks = [...document.querySelectorAll('.toc a')]
  if (tocLinks.length && 'IntersectionObserver' in window) {
    const visible = new Set()
    const io = new IntersectionObserver(entries => {
      entries.forEach(e => e.isIntersecting ? visible.add(e.target.id) : visible.delete(e.target.id))
      const first = tocLinks.find(a => visible.has(a.hash.slice(1)))
      if (first) tocLinks.forEach(a => a.classList.toggle('on', a === first))
    }, { rootMargin: '-64px 0px -60% 0px' })
    tocLinks.forEach(a => { const h = document.getElementById(decodeURIComponent(a.hash.slice(1))); if (h) io.observe(h) })
  }
})()
