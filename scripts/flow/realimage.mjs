// Image-specific controls and result lookup for the shared real Chrome session.
export const IMAGE_SETTINGS = { model: 'Nano Banana 2.1', aspect: '4:3', thinking: '高', count: 4 }

export async function prepareImage(page, settings) {
  const trigger = page.getByRole('button', { name: '设置触发器' })
  const model = page.getByRole('button', { name: '选择模型系列' })
  const choose = async name => {
    const text = page.getByText(name, { exact: true })
    const item = page.getByRole('radio').filter({ has: text })
    await item.click({ force: true })
    await page.getByRole('radio', { checked: true }).filter({ has: text }).waitFor({ timeout: 5000 })
  }
  try {
    await trigger.click({ force: true })
    await choose('图片')
    const shown = async () => (await model.innerText()).replace(/🍌|arrow_drop_down/g, '').trim()
    if (await shown() !== settings.model) {
      await model.click({ force: true })
      await page.getByRole('menuitem').filter({ has: page.getByText(settings.model, { exact: true }) }).click({ force: true })
    }
    if (await shown() !== settings.model) throw new Error(`model is ${await shown()}`)
    if (await page.getByText('付费方案专属', { exact: true }).isVisible()) throw new Error('「高」思考等级需要支持该选项的 Flow 账号')
    for (const option of [settings.aspect, settings.thinking, `x${settings.count}`]) await choose(option)
    const costText = await page.getByText(/生成将消耗/).first().innerText({ timeout: 3000 }).catch(() => '')
    const cost = costText.match(/([\d,]+)\s*个点数/)?.[1]
    await page.keyboard.press('Escape')
    return { ok: true, settings, cost: cost == null ? null : Number(cost.replaceAll(',', '')) }
  } catch (e) {
    return { ok: false, code: 'SETTINGS', error: e.message.split('\n')[0] }
  }
}

export async function waitForImages(page, count, submit, baseline, timeoutMs = 8 * 60000) {
  // Use rendered media IDs. The host persists this baseline before submitting so a
  // second browser process can recover results if the first one exits unexpectedly.
  const read = () => page.locator('flow-grid-tile-container').evaluateAll(tiles => tiles.map(tile => {
    const img = tile.querySelector('flow-image-tile img.image[src]')
    return { id: img ? new URL(img.src).pathname : null, label: tile.getAttribute('aria-label'), text: tile.innerText.trim() }
  }))
  const before = baseline ?? await read()
  const known = new Set(before.map(t => t.id).filter(Boolean))
  const knownErrors = new Set(before.filter(t => !t.id && /失败|无法生成|failed|error|异常活动/i.test(t.text))
    .map(t => `${t.label ?? ''}\0${t.text}`))
  await submit()
  const end = Date.now() + timeoutMs
  const ready = new Set()
  let errors = []
  while (Date.now() < end) {
    await page.waitForTimeout(1500)
    const tiles = await read()
    errors = []
    for (const tile of tiles) {
      if (tile.id && !known.has(tile.id)) ready.add(tile.id)
      else if (!tile.id && /失败|无法生成|failed|error|异常活动/i.test(tile.text)
        && !knownErrors.has(`${tile.label ?? ''}\0${tile.text}`)) errors.push(tile.text)
    }
    if (ready.size >= count || ready.size + errors.length >= count) break
  }
  if (!ready.size) return { ok: false, code: errors.length ? 'FAILED' : 'TIMEOUT', error: errors[0] || 'timeout waiting for Flow images' }
  return { ok: true, ids: [...ready].slice(0, count), failed: count - Math.min(ready.size, count) }
}
