import * as DialogPrimitive from '@radix-ui/react-dialog'
import { X } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { cn } from '@/lib/utils'

/**
 * A modal with a title, text and actions. On phones it slides up as a sheet from the bottom (easier to reach with a
 * thumb); from 640px it is a centred dialog. Escape and the close button dismiss it; focus stays inside while open.
 */
export function Dialog({
  open, onOpenChange, title, description, children, footer,
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  title: string
  description?: string
  children?: React.ReactNode
  footer?: React.ReactNode
}) {
  const { t } = useTranslation()
  return (
    <DialogPrimitive.Root open={open} onOpenChange={onOpenChange}>
      <DialogPrimitive.Portal>
        <DialogPrimitive.Overlay className="fixed inset-0 z-40 bg-ink/45" />
        <DialogPrimitive.Content
          // Escape first closes an open list (a time list) inside the dialog, and only then the dialog itself.
          onEscapeKeyDown={(e) => { if (document.querySelector('[role="dialog"] [role="listbox"]')) e.preventDefault() }}
          className={cn(
            'fixed z-50 flex max-h-[92dvh] w-full flex-col overflow-y-auto bg-surface shadow-xl focus:outline-none',
            'inset-x-0 bottom-0 rounded-t-[var(--radius-card)] pb-[env(safe-area-inset-bottom)]',
            'sm:inset-x-auto sm:bottom-auto sm:left-1/2 sm:top-1/2 sm:max-w-md sm:-translate-x-1/2 sm:-translate-y-1/2 sm:rounded-[var(--radius-card)]',
          )}
        >
          <div className="sticky top-0 z-10 flex items-start justify-between gap-3 bg-surface p-5 pb-2">
            <div>
              <DialogPrimitive.Title className="text-[18px] font-semibold text-ink">{title}</DialogPrimitive.Title>
              {description ? (
                <DialogPrimitive.Description className="mt-1 text-[15px] text-muted">{description}</DialogPrimitive.Description>
              ) : (
                <DialogPrimitive.Description className="sr-only">{title}</DialogPrimitive.Description>
              )}
            </div>
            <DialogPrimitive.Close className="-m-2 grid size-11 shrink-0 place-items-center rounded-full text-muted hover:bg-neutral-tint" aria-label={t('common.close')}>
              <X aria-hidden className="size-5" />
            </DialogPrimitive.Close>
          </div>
          {children && <div className="px-5 py-3">{children}</div>}
          {footer && <div className="sticky bottom-0 flex flex-col-reverse gap-2 border-t border-border/60 bg-surface p-5 pt-3 sm:flex-row sm:justify-end">{footer}</div>}
        </DialogPrimitive.Content>
      </DialogPrimitive.Portal>
    </DialogPrimitive.Root>
  )
}
