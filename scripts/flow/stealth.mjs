// 反检测补丁（等价于 puppeteer-extra-plugin-stealth / playwright-stealth 的那套 evasion），
// 在 context.addInitScript 里注入：每个页面在自身脚本之前执行，覆盖常见的自动化可检测点。
// 开关：FLOW_STEALTH=0 关闭（默认开启，§424）。
// 说明：本机实测这些点原本就“正常”（webdriver=false、真 GPU、真字体、无全局泄漏），所以这套补丁主要用于
// 满足“把常见反检测手段都试过”这一步；注入本身也是一种可检测的改动，`toString` 一并做了保护。
export const STEALTH_INIT = String.raw`
(() => {
  const origToString = Function.prototype.toString
  const sources = new WeakMap()
  const mark = (fn, orig) => { try { sources.set(fn, origToString.call(orig)) } catch {} ; return fn }
  const protect = () => {
    Function.prototype.toString = mark(function toString() {
      return sources.has(this) ? sources.get(this) : origToString.call(this)
    }, origToString)
  }
  const define = (obj, prop, getter) => {
    try {
      const d = Object.getOwnPropertyDescriptor(obj, prop)
      if (d && d.get) mark(getter, d.get)
      Object.defineProperty(obj, prop, { get: getter, configurable: true, enumerable: d ? d.enumerable : true })
    } catch {}
  }
  const wrap = (obj, prop, fn) => {
    try {
      const orig = obj[prop]
      mark(fn, orig)
      Object.defineProperty(obj, prop, { value: fn, configurable: true, writable: true })
    } catch {}
  }

  protect()

  // 1. navigator.webdriver —— 最基础的自动化标记
  define(Navigator.prototype, 'webdriver', () => false)

  // 2. window.chrome（无扩展的 profile 里 runtime 是缺失的；真 Chrome 页面里本来也没有，这里补成常见形态）
  if (!window.chrome) define(window, 'chrome', () => ({}))
  if (window.chrome && !window.chrome.runtime) {
    try { window.chrome.runtime = { id: undefined, connect: () => ({ onMessage: { addListener() {} }, postMessage() {}, disconnect() {} }), sendMessage() {}, getManifest: () => ({}) } } catch {}
  }
  if (window.chrome && !window.chrome.app) { try { window.chrome.app = { isInstalled: false, InstallState: { DISABLED: 'disabled', INSTALLED: 'installed', NOT_INSTALLED: 'not_installed' }, RunningState: { CANNOT_RUN: 'cannot_run', READY_TO_RUN: 'ready_to_run', RUNNING: 'running' } } } catch {} }

  // 3. 插件/编解码：空数组是无头浏览器的经典特征（真 Chrome 有 5 个 PDF 插件，本机本来就有，缺了才补）
  if (!navigator.plugins || navigator.plugins.length === 0) {
    const mk = (name, filename, desc) => { const p = Object.create(Plugin.prototype); Object.defineProperties(p, { name: { value: name }, filename: { value: filename }, description: { value: desc }, length: { value: 1 } }); return p }
    const list = [mk('PDF Viewer', 'internal-pdf-viewer', 'Portable Document Format'), mk('Chrome PDF Viewer', 'internal-pdf-viewer', 'Portable Document Format'), mk('Chromium PDF Viewer', 'internal-pdf-viewer', 'Portable Document Format')]
    list.item = i => list[i]
    define(Navigator.prototype, 'plugins', () => list)
  }

  // 4. permissions：Notification 的 query 结果要和 Notification.permission 一致（stealth 插件的经典项）
  if (navigator.permissions && navigator.permissions.query) {
    const origQuery = navigator.permissions.query.bind(navigator.permissions)
    wrap(navigator.permissions, 'query', function query(p) {
      if (p && p.name === 'notifications') return Promise.resolve({ state: typeof Notification !== 'undefined' ? Notification.permission : 'default', onchange: null })
      return origQuery(p)
    })
  }

  // 5. iframe.contentWindow：跨域 iframe 的访问应返回真实的 window
  try {
    const d = Object.getOwnPropertyDescriptor(HTMLIFrameElement.prototype, 'contentWindow')
    if (d && d.get) define(HTMLIFrameElement.prototype, 'contentWindow', function contentWindow() { return d.get.call(this) })
  } catch {}

  // 6. 语言列表兜底（真 Chrome 一定有地区 + 回退，缺了才补）
  if (!navigator.languages || navigator.languages.length < 2) define(Navigator.prototype, 'languages', () => ['zh-CN', 'zh'])

  // 7. 标记，方便自查注入是否生效
  define(window, '__stealth', () => true)
})()
`
