// UI rules check (HANDBOOK §343), run by `npm run lint` next to check-layout.mjs. One way to do each thing:
//   confirm  -> useConfirm()           not window.confirm / alert
//   feedback -> notify.ok/fail         not toast.add
//   controls -> shadcn parts / <Press> not raw <button> <select> <input> <textarea>
//   colours  -> design tokens          not red-500 / amber-600 ...
//   states   -> components/states     centered on the canvas, without a surrounding card
// Skips components/ui (shadcn), and the few files that ARE the shared parts.
import { readdirSync, readFileSync } from 'node:fs'
import { join, relative } from 'node:path'
import ts from 'typescript'

const SRC = new URL('../src', import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')
const SKIP = ['components/ui/', 'api.gen.ts']
const OWN = {   // file -> rule ids it is allowed to break (it implements the shared part)
  'components/press.tsx': ['raw-control'], 'lib/notify.ts': ['toast-add'], 'components/confirm.tsx': [], 'status.tsx': [],
  'components/title-tooltips.tsx': ['raw-control'],
}
const COLOR = '(?:red|green|amber|orange|yellow|blue|sky|emerald|lime|rose|pink|purple|violet|indigo|teal|cyan|fuchsia|slate|gray|zinc|neutral|stone)'
const RULES = [
  { id: 'confirm', msg: 'use useConfirm() from components/confirm, not window.confirm/alert', re: /\b(window\.)?(confirm|alert)\(/ },
  { id: 'toast-add', msg: 'use notify.ok/info/fail from lib/notify, not toast.add', re: /\btoast\.add\(/ },
  { id: 'raw-control', msg: 'use a shadcn part or <Press>/<FilePicker> from components/press, not a raw control', re: /<(button|select|input|textarea)[\s>]/ },
  { id: 'colour', msg: 'use design tokens (pass/warn/fail/destructive/muted ...), not a palette colour', re: new RegExp(`\b(?:text|bg|border|ring|fill|stroke|from|to|via)-${COLOR}-\d{2,3}\b`) },
  { id: 'hex', msg: 'no hard-coded hex colours in class strings', re: /\b(?:text|bg|border|ring)-\[#[0-9a-fA-F]{3,8}\]/ },
]

const STATE_COMPONENTS = new Set(['ContentState', 'EmptyState', 'ErrorState'])
const STATE_CONTAINERS = new Set(['Card', 'CardContent', 'Panel'])
const TEXT_ELEMENTS = new Set(['div', 'p', 'section', 'Muted', 'CardTitle', 'CardDescription'])
const EMPTY_COPY = /^(?:暂无|还没有|尚未采用|没有符合|先(?:采用|定稿)|等待左侧动作|回收站是空的)/

function checkContentStates(source, report) {
  const names = new Map()
  const constValues = new Map()
  for (const statement of source.statements) {
    if (!ts.isImportDeclaration(statement) || !ts.isStringLiteral(statement.moduleSpecifier)) continue
    const module = statement.moduleSpecifier.text
    if (/(?:^|\/)ui\/empty(?:\.tsx)?$/.test(module) && !source.fileName.endsWith('components/states.tsx')) {
      report(statement, 'state-component', 'Use ContentState, EmptyState or ErrorState from components/states.')
    }
    const imports = statement.importClause?.namedBindings
    if (imports && ts.isNamedImports(imports)) {
      for (const item of imports.elements) names.set(item.name.text, (item.propertyName ?? item.name).text)
    }
  }
  function collectConstants(node) {
    if (ts.isVariableDeclaration(node) && ts.isIdentifier(node.name) && (node.parent.flags & ts.NodeFlags.Const)) {
      const name = node.name.text
      constValues.set(name, constValues.has(name) ? null : node.initializer)
    }
    ts.forEachChild(node, collectConstants)
  }
  collectConstants(source)

  const tag = node => {
    if (!ts.isJsxElement(node) && !ts.isJsxSelfClosingElement(node)) return null
    const name = (ts.isJsxElement(node) ? node.openingElement : node).tagName.getText(source)
    return names.get(name) ?? name
  }
  const isCard = node => {
    if (STATE_CONTAINERS.has(tag(node))) return true
    if (!ts.isJsxElement(node)) return false
    return node.openingElement.attributes.properties.some(attr => ts.isJsxAttribute(attr)
      && attr.name.getText(source) === 'className' && /\bbg-card\b/.test(attr.initializer?.getText(source) ?? ''))
  }
  const text = (node, depth = 0) => {
    if (!node || depth > 5) return ''
    if (ts.isJsxText(node) || ts.isStringLiteral(node) || ts.isNoSubstitutionTemplateLiteral(node)) return node.text
    if (ts.isTemplateExpression(node)) return node.head.text
    if (ts.isJsxExpression(node) || ts.isParenthesizedExpression(node)) return text(node.expression, depth + 1)
    if (ts.isIdentifier(node)) return text(constValues.get(node.text), depth + 1)
    if (ts.isConditionalExpression(node)) return text(node.whenTrue, depth + 1) || text(node.whenFalse, depth + 1)
    return ''
  }
  const isStandalone = node => {
    let parent = node.parent
    while (parent && (ts.isParenthesizedExpression(parent) || ts.isJsxExpression(parent) || ts.isJsxFragment(parent))) parent = parent.parent
    return parent && (ts.isReturnStatement(parent) || ts.isConditionalExpression(parent)
      || (ts.isBinaryExpression(parent) && (parent.operatorToken.kind === ts.SyntaxKind.AmpersandAmpersandToken
        || parent.operatorToken.kind === ts.SyntaxKind.BarBarToken)))
  }
  function visit(node) {
    const name = tag(node)
    if (STATE_COMPONENTS.has(name)) {
      for (let parent = node.parent; parent; parent = parent.parent) {
        if (isCard(parent)) {
          report(node, 'state-container', 'Place the shared state directly in the content area, outside Card or Panel.')
          break
        }
      }
    } else if (ts.isJsxElement(node) && TEXT_ELEMENTS.has(name) && (name === 'CardTitle' || isStandalone(node))) {
      const copy = node.children.map(child => text(child)).join('').trim()
      if (EMPTY_COPY.test(copy)) report(node, 'state-text', 'Use EmptyState for a standalone message, or InlineState next to real content.')
    }
    ts.forEachChild(node, visit)
  }
  visit(source)
}

function* files(dir) {
  for (const e of readdirSync(dir, { withFileTypes: true })) {
    const p = join(dir, e.name)
    if (e.isDirectory()) yield* files(p)
    else if (/\.tsx?$/.test(e.name)) yield p
  }
}

let bad = 0
for (const f of files(SRC)) {
  const rel = relative(SRC, f).split(String.fromCharCode(92)).join('/')
  if (SKIP.some(s => rel.startsWith(s) || rel === s)) continue
  const allowed = OWN[rel] ?? []
  const content = readFileSync(f, 'utf8')
  content.split(/\r?\n/).forEach((line, i) => {
    if (/^\s*(\/\/|\*|\/\*)/.test(line)) return
    for (const r of RULES) if (!allowed.includes(r.id) && r.re.test(line)) { console.log(`${rel}:${i + 1}  [${r.id}] ${r.msg}`); bad++ }
  })
  if (rel.endsWith('.tsx')) {
    const source = ts.createSourceFile(rel, content, ts.ScriptTarget.Latest, true, ts.ScriptKind.TSX)
    checkContentStates(source, (node, rule, message) => {
      const { line } = source.getLineAndCharacterOfPosition(node.getStart(source))
      console.log(`${rel}:${line + 1}  [${rule}] ${message}`)
      bad++
    })
  }
}
if (bad) { console.log(`\n${bad} UI rule problem(s). See docs/HANDBOOK.md §343.`); process.exit(1) }
console.log('ui check: ok')
