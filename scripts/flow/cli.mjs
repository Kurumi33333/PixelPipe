// node scripts/flow/cli.mjs check
// node scripts/flow/cli.mjs video --image a.png --ref "Figure walking in place" --prompt-file p.txt --out out.mp4 [--seconds 4] [--model "Omni 1.1 Flash"] [--aspect 9:16] [--resolution 360p] [--headed] [--dry] [--manual]
// node scripts/flow/cli.mjs balance        -> {ok, balance}: the Flow points left
// Prints one JSON line on stdout ({ok:true,...} or {ok:false,code,error}); logs go to stderr. Exit code 0 ok, 1 failure.
import fs from 'node:fs'
import { withFlow, generate, downloadNewest, readBalance, FlowError } from './flow.mjs'

const [cmd, ...rest] = process.argv.slice(2)
const arg = n => { const i = rest.indexOf('--' + n); return i < 0 ? undefined : rest[i + 1] }
const done = (o, code = 0) => { console.log(JSON.stringify(o)); process.exit(code) }

try {
  if (cmd === 'check') {
    await withFlow(async () => {})
    done({ ok: true, signedIn: true })
  } else if (cmd === 'video') {
    const prompt = arg('prompt') ?? (arg('prompt-file') ? fs.readFileSync(arg('prompt-file'), 'utf8') : '')
    const out = arg('out')
    if (!arg('image') || !out) throw new FlowError('SUBMIT', 'usage: video --image <png> [--ref <title>] (--prompt <t> | --prompt-file <f>) --out <mp4> [--seconds 4]')
    // validate inputs before spending a browser launch
    if (!fs.existsSync(arg('image'))) throw new FlowError('NOREF', `image not found: ${arg('image')}`)
    if (!prompt.trim()) throw new FlowError('SUBMIT', 'empty prompt')
    const res = await withFlow(async page => {
      const g = await generate(page, { image: arg('image'), refVideo: arg('ref'), prompt, seconds: arg('seconds') && Number(arg('seconds')), model: arg('model'), aspect: arg('aspect'), resolution: arg('resolution'), dry: rest.includes('--dry'), manual: rest.includes('--manual') })
      if (g.dry) return { cost: g.cost, dry: true }
      await downloadNewest(page, out)
      return { ...g, balance: await readBalance(page) }   // after the purchase: the balance and what it cost
    }, { headless: !rest.includes('--headed'), slowMo: rest.includes('--headed') ? 300 : 0 })   // --headed: visible browser, slowed down so the steps can be followed
    done({ ok: true, out, ...res })
  } else if (cmd === 'balance') {
    done({ ok: true, balance: await withFlow(readBalance) })
  } else if (cmd === 'download') {   // a tile of the project (--nth 0 = newest), e.g. to pick up a video whose job died after the purchase
    if (!arg('out')) throw new FlowError('SUBMIT', 'usage: download --out <mp4> [--nth 0]')
    await withFlow(page => downloadNewest(page, arg('out'), Number(arg('nth') ?? 0)))
    done({ ok: true, out: arg('out') })
  } else {
    done({ ok: false, code: 'USAGE', error: 'commands: check | balance | video | download' }, 1)
  }
} catch (e) {
  done({ ok: false, code: e.code ?? 'ERROR', error: e.message.split('\n')[0] }, 1)
}
