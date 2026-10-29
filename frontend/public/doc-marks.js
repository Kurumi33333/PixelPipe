// Change marks for the proposal preview (handbook §45). One script for every format: the review dialog calls it on its own
// md / txt rendering, and the backend adds it to an html document, which runs on the isolated preview origin and is driven by
// postMessage from the dialog. Changed text is matched against the plain text of the diff's changed lines.
(() => {
  const STYLE = `
.pp-chg{background:rgba(34,197,94,.16)!important;box-shadow:inset 3px 0 0 rgb(34,197,94);border-radius:2px}
.pp-chg.pp-del{background:rgba(239,68,68,.14)!important;box-shadow:inset 3px 0 0 rgb(239,68,68)}
.pp-chg.pp-on{outline:2px solid rgb(234,88,12);outline-offset:1px}
mark.pp-hit{background:rgba(250,204,21,.45);color:inherit;border-radius:2px;padding:0 1px}
mark.pp-hit.pp-on{background:rgba(250,204,21,.9);outline:2px solid rgb(234,88,12)}`
  const BLOCK = 'p,li,h1,h2,h3,h4,h5,h6,td,th,dt,dd,blockquote,pre,summary,figcaption,caption,label,[data-line]'
  const state = new WeakMap()
  const norm = s => s.replace(/\s+/g, ' ').trim()

  function texts(root) {
    const out = []
    const w = root.ownerDocument.createTreeWalker(root, NodeFilter.SHOW_TEXT, {
      acceptNode: n => (n.parentElement?.closest('script,style,noscript,template') || !n.data.trim() ? NodeFilter.FILTER_REJECT : NodeFilter.FILTER_ACCEPT),
    })
    while (w.nextNode()) out.push(w.currentNode)
    return out
  }

  function clear(root) {
    for (const m of root.querySelectorAll('mark.pp-hit')) m.replaceWith(...m.childNodes)
    for (const el of root.querySelectorAll('.pp-chg')) el.classList.remove('pp-chg', 'pp-del', 'pp-on')
    root.normalize()
  }

  /** The control that shows a hidden part of a tabbed page: a link to its id, or a tab button naming it
   *  (`#page-creatures` ← `data-panel="creatures"`). */
  function opener(el) {
    for (let e = el; e && e !== el.ownerDocument.body; e = e.parentElement) {
      if (!e.id || getComputedStyle(e).display !== 'none') continue
      const ids = [e.id, e.id.replace(/^(page|panel|tab|section)[-_]/, '')]
      for (const id of ids) {
        const q = CSS.escape(id)
        const b = el.ownerDocument.querySelector(`[href="#${q}"],[aria-controls="${q}"],[data-panel="${q}"],[data-page="${q}"],[data-tab="${q}"],[data-target="${q}"],[data-target="#${q}"]`)
        if (b) return b
      }
    }
    return null
  }
  const visible = el => el.getClientRects().length > 0 || !!opener(el)

  function reveal(el) {
    for (let i = 0; i < 3 && !el.getClientRects().length; i++) opener(el)?.click()
    for (let d = el.closest('details'); d; d = d.parentElement?.closest('details')) d.open = true
    el.scrollIntoView({ block: 'center', behavior: 'smooth' })
  }

  /** Mark the blocks whose text is a changed line (or part of one); then, if `focus` is given, every mention of it,
   *  preferring the mentions inside changed blocks. Returns how many of each there are. */
  function apply(root, { snippets = [], del = false, focus = '' } = {}) {
    const doc = root.ownerDocument
    if (!doc.getElementById('pp-marks-style')) {
      const s = doc.createElement('style')
      s.id = 'pp-marks-style'
      s.textContent = STYLE
      ;(doc.head || doc.documentElement).appendChild(s)
    }
    clear(root)
    const want = new Map()
    for (const s of snippets.map(norm).filter(s => s.length >= 2)) want.set(s, (want.get(s) || 0) + 1)
    const long = [...want.keys()].filter(s => s.length >= 4)
    const nodes = texts(root)
    // short lines ("人物") match exactly, and only when the document does not have more of them than the change adds
    const exact = new Map()
    for (const n of nodes) { const t = norm(n.data); if (want.has(t)) exact.set(t, (exact.get(t) || 0) + 1) }
    // a run of changed text with nothing unchanged in between is one change: the steps go from run to run
    const blocks = []
    let inRun = false
    for (const n of nodes) {
      const t = norm(n.data)
      // a piece of a line counts when it is a good part of it (a bold name inside a long list line is not that line)
      const hit = t.length >= 4
        ? long.some(s => (s.includes(t) && (t.length >= 12 || t.length * 2 >= s.length)) || (s.length >= 6 && t.includes(s)))
        : want.has(t) && exact.get(t) <= want.get(t)
      const el = n.parentElement
      const blk = el.closest(BLOCK) && root.contains(el.closest(BLOCK)) ? el.closest(BLOCK) : el
      if (!hit) { if (!blk.classList.contains('pp-chg')) inRun = false; continue }
      if (blk === root || blk === doc.body || blk.classList.contains('pp-chg')) continue
      blk.classList.add('pp-chg')
      if (del) blk.classList.add('pp-del')
      if (!visible(blk)) continue   // hidden with no tab to open it: marked, but not a step
      if (!inRun) blocks.push(blk)
      inRun = true
    }
    const hits = []
    let inChanges = false
    if (focus) {
      const all = texts(root).filter(n => n.data.includes(focus))
      const inside = all.filter(n => n.parentElement.closest('.pp-chg'))
      inChanges = inside.length > 0
      for (const n of (inChanges ? inside : all).filter(n => visible(n.parentElement))) {
        let cur = n
        for (let i = cur.data.indexOf(focus); i >= 0; i = cur.data.indexOf(focus)) {
          const rest = cur.splitText(i)
          cur = rest.splitText(focus.length)
          const m = doc.createElement('mark')
          m.className = 'pp-hit'
          rest.replaceWith(m)
          m.appendChild(rest)
        }
      }
      hits.push(...root.querySelectorAll('mark.pp-hit'))
    }
    state.set(root, { blocks, hits })
    return { changes: blocks.length, hits: hits.length, inChanges }
  }

  /** Show the i-th mention of the focus, or with no focus the i-th changed block. */
  function go(root, i) {
    const s = state.get(root)
    if (!s) return
    const list = s.hits.length ? s.hits : s.blocks
    for (const el of root.querySelectorAll('.pp-on')) el.classList.remove('pp-on')
    const el = list[i]
    if (!el) return
    el.classList.add('pp-on')
    reveal(el)
  }

  window.ppMarks = { apply, go }

  if (window.parent !== window) {
    let last = null
    let moved = false
    addEventListener('message', e => {
      if (e.source !== window.parent || !e.data || typeof e.data.pp !== 'string') return
      if (e.data.pp === 'apply') {
        last = e.data
        moved = false
        const run = (tries) => {
          if (last !== e.data) return
          const r = apply(document.body, e.data)
          // a page that builds itself from its data after load may not be there yet
          if (!r.changes && tries > 0) setTimeout(() => run(tries - 1), 400)
          else {
            parent.postMessage({ pp: 'state', ...r }, '*')
            go(document.body, 0)
            // pages that reset their scroll while starting up would undo the first jump
            setTimeout(() => { if (last === e.data && !moved) go(document.body, 0) }, 700)
          }
        }
        run(3)
      } else if (e.data.pp === 'go') { moved = true; go(document.body, e.data.i) }
    })
    parent.postMessage({ pp: 'ready' }, '*')
  }
})()
