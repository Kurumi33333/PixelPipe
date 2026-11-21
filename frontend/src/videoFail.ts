/** Why a video draw failed, in words that say what happened and what to do. The error string is "CODE: detail" from the Flow
 *  server (`scripts/flow/flow.mjs`) or from cutting the video into frames (`videoframes.VideoError`). */
export function failReason(error: string | null | undefined, hasVideo: boolean, image = false): { short: string; long: string } {
  const code = error?.split(':')[0]
  const detail = error?.slice((code?.length ?? 0) + 1).trim() ?? ''
  if (code === 'VIEWS') return { short: hasVideo ? '三个方向无法切分' : '设计稿无法作为视频参考', long: detail }
  if (hasVideo) {
    switch (code) {
      case 'BG': return { short: '背景不是纯色', long: '视频四角不是同一种纯色，没法自动抠出人物。可以播放看看；背景脏就重抽。' }
      case 'EDGE': return { short: '人物出框', long: '人物碰到了画面边缘，自动裁切会缺一块。可以播放看看；确实出框就重抽。' }
      case 'SHORT': return { short: '视频太短', long: '视频比一个动作周期还短，切不出完整循环。重抽，或把时长调长。' }
      case 'LOOP': return { short: '没找到循环', long: '没找到首尾接得上的循环片段，也没法凑出近似的一段。可以播放看看，动作本身没问题就点「继续处理」再试。' }
      default: return { short: '转帧失败', long: `视频已生成，但转成像素帧时失败：${error ?? '未知错误'}` }
    }
  }
  switch (code) {
    case 'FAILED':
      return /异常活动|unusual activity/i.test(detail)
        ? { short: 'Flow 拒绝：检测到异常活动', long: 'Flow 返回「检测到异常活动」：它把这个账号或浏览器标记了（常见原因是它把自动操作当成了异常）。不是画面或提示词的问题。为了不再加重，系统会暂停一段时间不再提交，也不会自动重试；先在 Flow 页面里手动打开、确认没有风控提示，等一会儿再抽。' }
        : { short: 'Flow 没出结果', long: `Flow 拒绝了这次生成：${detail || '没有给出原因'}。` }
    case 'COOLDOWN': return { short: 'Flow 暂停中', long: `刚被 Flow 标记过异常活动，为了安全暂停提交一段时间（还要约 ${detail.match(/(\d+) more minutes/)?.[1] ?? '几'} 分钟）。时间到了再抽，这条没有花点数。` }
    case 'EXTENSION': return { short: '浏览器扩展没连上', long: '还没提交，没花点数。去 Chrome 工具栏点一下 Playwright 扩展图标，允许连接，然后重抽这一条。' }
    case 'LOGIN': return { short: 'Flow 登录过期', long: 'Flow 的登录过期了，到 Flow 页面重新登录后再抽。' }
    case 'BUSY': return { short: 'Flow 浏览器被占用', long: 'Flow 用的浏览器配置正被别的窗口占着，关掉那个窗口后再抽。' }
    case 'NETWORK': return { short: 'Flow 打不开', long: 'flow.google.com 没有加载出来，检查网络后再抽。' }
    case 'PROJECT': return { short: '找不到 Flow 项目', long: '在 Flow 里找不到配置的项目，检查设置里的项目地址。' }
    case 'NOREF': return { short: '找不到参考图', long: 'Flow 里没找到刚上传的参考图，重抽一次。' }
    case 'TIMEOUT': return { short: 'Flow 等太久', long: 'Flow 超时没有出结果，可能在排队，稍后再抽。' }
    case 'DOWNLOAD': return image ? { short: '图片下载失败', long: 'Flow 已生成，可在 Flow 项目里查看。' }
      : { short: '视频下载失败', long: 'Flow 已生成，但视频没下载下来，重抽一次。' }
    case 'SUBMIT': case 'SETTINGS': return { short: 'Flow 页面没响应', long: `没能在 Flow 页面里提交这次生成（${code}）：${detail}。重抽一次，仍不行就看 Flow 页面有没有弹窗。` }
    default: return { short: '没画成', long: error ?? '未知错误' }
  }
}
