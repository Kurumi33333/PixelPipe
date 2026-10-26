// Workflow overview ("流程总览"): the whole pipeline as a read-only node graph that snakes to fit the page width.
// Each node shows its progress and what is waiting; clicking opens the page where that step is done.
import { useNavigate } from '@tanstack/react-router'
import { Background, Handle, MarkerType, Position, ReactFlow, type Edge, type Node, type NodeProps } from '@xyflow/react'
import '@xyflow/react/dist/style.css'
import { WorkflowIcon } from 'lucide-react'
import { useEffect, useMemo, useRef, useState } from 'react'
import { Empty, EmptyDescription, EmptyHeader, EmptyMedia, EmptyTitle } from '@/components/ui/empty'
import { Skeleton } from '@/components/ui/skeleton'
import { cn } from '@/lib/utils'
import { columnsFor, layout, NODE_H, NODE_W, sides, useWorkflow, type WorkflowNode } from './workflow'
import { Muted, Page, PageTitle, row, stack } from '@/components/layout'

// What a card says about itself. `todo` with some progress is work under way, not "not started".
type Look = 'todo' | 'progress' | 'active' | 'done' | 'blocked'
const LOOK_LABEL: Record<Look, string> = { todo: '未开始', progress: '进行中', active: '需要你', done: '已完成', blocked: '等上游' }
const lookOf = (n: WorkflowNode): Look => (n.state === 'todo' && n.count ? 'progress' : n.state)

// state colour on ring, status dot, progress fill (existing --pass / primary tokens)
const LOOK_STYLE: Record<Look, { card: string; dot: string; bar: string }> = {
  todo: { card: 'ring-foreground/10', dot: 'bg-muted-foreground/40', bar: 'bg-muted-foreground/40' },
  progress: { card: 'ring-foreground/15', dot: 'bg-foreground/60', bar: 'bg-foreground/50' },
  active: { card: 'ring-2 ring-primary shadow-md', dot: 'bg-primary animate-pulse', bar: 'bg-primary' },
  done: { card: 'ring-pass/50', dot: 'bg-pass', bar: 'bg-pass' },
  blocked: { card: 'ring-foreground/10 border border-dashed border-muted-foreground/40 bg-muted/40', dot: 'bg-muted-foreground/30', bar: 'bg-muted-foreground/30' },
}

type FlowNode = Node<{ node: WorkflowNode; open: () => void }, 'step'>

// Every side has a handle so an edge can leave sideways within a row or downwards to the next row.
const HANDLES = [['l', Position.Left], ['r', Position.Right], ['t', Position.Top], ['b', Position.Bottom]] as const
const hidden = '!size-1 !min-w-0 !border-0 !bg-transparent'

function StepNode({ data }: NodeProps<FlowNode>) {
  const { node } = data
  const look = lookOf(node)
  const s = LOOK_STYLE[look]
  const pct = node.total ? Math.min(100, Math.round(((node.count ?? 0) / node.total) * 100)) : null
  return (
    <button type="button" data-testid="workflow-node" data-node={node.id} data-state={node.state}
      style={{ width: NODE_W, height: NODE_H }}
      className={cn(stack('sm'), 'cursor-pointer overflow-hidden rounded-xl bg-card p-3.5 text-left text-sm text-card-foreground ring-1 outline-none transition-shadow hover:shadow-lg focus-visible:ring-2 focus-visible:ring-ring', s.card)}>
      {HANDLES.map(([id, p]) => <Handle key={`t${id}`} id={id} type="target" position={p} isConnectable={false} className={hidden} />)}
      {HANDLES.map(([id, p]) => <Handle key={`s${id}`} id={id} type="source" position={p} isConnectable={false} className={hidden} />)}
      <div className={row('sm', { align: 'center' })}>
        <span className={cn('size-2 shrink-0 rounded-full', s.dot)} />
        <span className="min-w-0 flex-1 truncate font-medium">{node.label}</span>
        <span className={cn('shrink-0 text-xs', look === 'active' ? 'font-medium text-primary' : 'text-muted-foreground')}>{LOOK_LABEL[look]}</span>
      </div>
      {pct != null ? (
        <div className={row('sm', { align: 'center' })}>
          <div role="progressbar" aria-valuenow={node.count ?? 0} aria-valuemax={node.total ?? 0} className="h-1.5 flex-1 overflow-hidden rounded-full bg-muted">
            <div className={cn('h-full rounded-full', s.bar)} style={{ width: `${pct}%` }} />
          </div>
          <span className="shrink-0 text-xs tabular-nums text-muted-foreground">{node.count ?? 0}/{node.total}</span>
        </div>
      ) : node.count != null && <span className="text-lg leading-none font-semibold tabular-nums">{node.count}</span>}
      <p className="mt-auto line-clamp-2 text-xs text-muted-foreground">{node.hint}</p>
    </button>
  )
}

const nodeTypes = { step: StepNode }
const PAD = 24

export function WorkflowPage({ pid }: { pid: string }) {
  const { data: wf, error } = useWorkflow(pid)
  const navigate = useNavigate()
  // the canvas width decides how many stages share a row
  const box = useRef<HTMLDivElement>(null)
  const [width, setWidth] = useState(0)
  useEffect(() => {
    const el = box.current
    if (!el) return
    const ro = new ResizeObserver(([e]) => setWidth(e.contentRect.width))
    ro.observe(el)
    return () => ro.disconnect()
  }, [!!wf]) // eslint-disable-line react-hooks/exhaustive-deps -- the canvas mounts once data arrives
  const cols = columnsFor(width)

  const { nodes, edges, height } = useMemo(() => {
    if (!wf || !width) return { nodes: [] as FlowNode[], edges: [] as Edge[], height: 0 }
    const pos = layout(wf, cols)
    const open = (page: string) => () => {
      if (page === 'export') navigate({ to: '/p/$pid/export', params: { pid } })
      else if (page === '') navigate({ to: '/p/$pid', params: { pid } })
      else navigate({ to: `/p/${pid}/${page}` as '/' })
    }
    const live = new Set(wf.nodes.filter(n => n.state === 'active').map(n => n.id))
    const used = Object.values(pos)
    const span = Math.max(...used.map(p => p.x)) + NODE_W
    const shift = Math.max(0, (width - span) / 2) // centre a short chain instead of leaving it on the left
    return {
      nodes: wf.nodes.map<FlowNode>(n => ({ id: n.id, type: 'step', position: { x: pos[n.id].x + shift, y: pos[n.id].y + PAD }, data: { node: n, open: open(n.page) } })),
      edges: wf.edges.filter(([a, b]) => pos[a] && pos[b]).map<Edge>(([a, b]) => {
        const [sourceHandle, targetHandle] = sides(pos[a], pos[b])
        return {
          id: `${a}->${b}`, source: a, target: b, sourceHandle, targetHandle, type: 'smoothstep',
          animated: live.has(b),
          markerEnd: { type: MarkerType.ArrowClosed, width: 16, height: 16, color: 'var(--muted-foreground)' },
        }
      }),
      height: Math.max(...used.map(p => p.y)) + NODE_H + PAD * 2,
    }
  }, [wf, pid, navigate, cols, width])

  if (error && !wf) return <p className="text-sm text-destructive">流程总览加载失败：{error.message}</p>
  if (!wf) return <Skeleton className="h-96 w-full" />
  if (!wf.nodes.length) {
    return (
      <Empty className="max-w-3xl border">
        <EmptyHeader>
          <EmptyMedia variant="icon"><WorkflowIcon /></EmptyMedia>
          <EmptyTitle>还没有流程节点</EmptyTitle>
          <EmptyDescription>项目有了世界观和资产之后，这里会显示整条制作流水线。</EmptyDescription>
        </EmptyHeader>
      </Empty>
    )
  }
  const waiting = wf.nodes.filter(n => n.state === 'active')
  return (
    <Page width="wide" gap="md">
      <div className="flex flex-wrap items-baseline gap-x-3 gap-y-1">
        <PageTitle>流程总览</PageTitle>
        <Muted size="sm">
          {waiting.length ? `现在需要你：${waiting.map(n => n.label).join('、')}` : '没有待处理的步骤'}
        </Muted>
      </div>
      <div ref={box} data-testid="workflow-canvas" style={{ height: height || 320 }}
        className="overflow-hidden rounded-xl border bg-card/40 [--xy-background-color:transparent] [&_.react-flow__edge-path]:stroke-muted-foreground/60 [&_.react-flow__attribution]:bg-transparent [&_.react-flow__attribution_a]:text-muted-foreground/60">
        {width > 0 && (
          // 1:1 and fixed: the layout already fits the width, so there is nothing to pan or zoom
          <ReactFlow nodes={nodes} edges={edges} nodeTypes={nodeTypes} defaultViewport={{ x: 0, y: 0, zoom: 1 }}
            panOnDrag={false} zoomOnScroll={false} zoomOnPinch={false} zoomOnDoubleClick={false} preventScrolling={false}
            nodesDraggable={false} nodesConnectable={false} elementsSelectable={false}
            onNodeClick={(_, n) => n.data.open()} /* also what Enter on the focused card button bubbles to */>
            <Background gap={20} size={1} color="var(--border)" />
          </ReactFlow>
        )}
      </div>
    </Page>
  )
}
