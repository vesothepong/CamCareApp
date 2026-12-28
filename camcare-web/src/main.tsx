import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { RouterProvider } from 'react-router'
import './i18n'
import './index.css'
import { UpdatePrompt } from '@/components/UpdatePrompt'
import { ApiError } from '@/lib/api'
import { session } from '@/lib/session'
import { preloadArea, router } from '@/router'

// Is there still a session cookie from an earlier visit? The guards show a spinner until this answers.
void session.restore()
preloadArea(window.location.pathname)

// A tab left open over an update asks for files that are gone: load the new version instead of showing an error.
window.addEventListener('vite:preloadError', () => window.location.reload())

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      // Retry only when the network or server hiccupped, never on "not allowed" or "not found".
      retry: (count, error) => count < 2 && (!(error instanceof ApiError) || error.status === 0 || error.status >= 500),
    },
  },
})

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <RouterProvider router={router} />
      <UpdatePrompt />
    </QueryClientProvider>
  </StrictMode>,
)
