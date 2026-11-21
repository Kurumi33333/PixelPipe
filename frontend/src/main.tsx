import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { RouterProvider } from '@tanstack/react-router'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { ConfirmProvider } from '@/components/confirm'
import { Toaster } from '@/components/ui/toast'
import { TitleTooltips } from '@/components/title-tooltips'
import { TooltipProvider } from '@/components/ui/tooltip'
import { cssMs } from '@/lib/motion'
import './index.css'
import { router } from './router'
import { ThemeProvider } from './theme'

const queryClient = new QueryClient({
  defaultOptions: { queries: { staleTime: 2000, retry: 1, refetchOnWindowFocus: true } },
})

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <ThemeProvider>
      <QueryClientProvider client={queryClient}>
        <TooltipProvider delay={cssMs('--tooltip-delay', 450)} timeout={cssMs('--tooltip-handoff', 300)}>
          <TitleTooltips />
          <Toaster>
            <ConfirmProvider>
              <RouterProvider router={router} />
            </ConfirmProvider>
          </Toaster>
        </TooltipProvider>
      </QueryClientProvider>
    </ThemeProvider>
  </StrictMode>,
)
