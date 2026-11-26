import { useEffect, useState } from 'react'
import { FlowCooldownError } from '@/api'
import { useConfirm } from '@/components/confirm'

function CooldownMessage({ seconds }: { seconds: number }) {
  const [until] = useState(() => performance.now() + seconds * 1000)
  const [remaining, setRemaining] = useState(() => Math.ceil(seconds))
  useEffect(() => {
    const timer = window.setInterval(() => {
      const next = Math.max(0, Math.ceil((until - performance.now()) / 1000))
      setRemaining(next)
      if (next === 0) window.clearInterval(timer)
    }, 250)
    return () => window.clearInterval(timer)
  }, [until])
  if (!remaining) return '冷却已结束，可以提交生成。'
  const clock = [Math.floor(remaining / 60), remaining % 60].map(n => String(n).padStart(2, '0')).join(':')
  return <>工作台冷却剩余 <span role="timer" className="tabular-nums">{clock}</span>。现在重试仍可能被 Flow 拒绝。</>
}

export function useFlowSubmission() {
  const ask = useConfirm()
  return async (specs: number[], submit: (spec: number, confirmedUntil?: number) => Promise<unknown>) => {
    let confirmedUntil: number | undefined
    let queued = 0
    for (const spec of specs) {
      for (;;) {
        try {
          await submit(spec, confirmedUntil)
          queued++
          break
        } catch (error) {
          if (!(error instanceof FlowCooldownError) || error.until === confirmedUntil) throw error
          if (!await ask({
            title: 'Flow 正在冷却',
            description: <CooldownMessage key={error.until} seconds={error.remainingSeconds} />,
            cancelLabel: '继续等待',
            confirmLabel: '放弃冷却并重试',
          })) return queued
          confirmedUntil = error.until
        }
      }
    }
    return queued
  }
}
