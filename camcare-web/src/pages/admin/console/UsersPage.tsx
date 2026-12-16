import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Ban, RotateCcw, Users } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { PageHeader } from '@/components/layout/PageHeader'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Dialog } from '@/components/ui/dialog'
import { EmptyState, ErrorState, Skeleton } from '@/components/ui/states'
import { Spinner } from '@/components/ui/spinner'
import { StatusPill } from '@/components/ui/status-pill'
import { consoleApi, type AdminUser, type Page } from '@/lib/admin'
import { day, type Language } from '@/lib/format'
import { displayPhone } from '@/lib/phone'
import { useSession } from '@/lib/session'
import { cn } from '@/lib/utils'
import { FilterSelect, Pager, SearchBox, useListFilter } from './ListParts'

const roles = ['', 'customer', 'provider', 'admin'] as const

/** /admin/users: every account, with suspend and reinstate for customers and providers. */
export function AdminUsersPage() {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const [filter, update] = useListFilter()
  const queryClient = useQueryClient()
  const state = useSession()
  const myId = state.status === 'signedIn' ? state.me.id : ''
  const key = ['admin', 'users', filter]
  const list = useQuery({ queryKey: key, queryFn: () => consoleApi.users(filter), placeholderData: keepPreviousData })
  const [confirm, setConfirm] = useState<AdminUser | null>(null)
  const change = useMutation({
    mutationFn: (u: AdminUser) => consoleApi.setUserStatus(u.id, u.status === 'active'),
    onSuccess: (updated) => {
      queryClient.setQueryData<Page<AdminUser>>(key, (page) => page && { ...page, items: page.items.map((u) => (u.id === updated.id ? updated : u)) })
      void queryClient.invalidateQueries({ queryKey: ['admin', 'users'] })
      setConfirm(null)
    },
  })

  return (
    <div>
      <PageHeader title={t('nav.users')} description={t('console.usersDescription')} />
      <div role="tablist" aria-label={t('console.roleFilter')} className="mb-3 flex gap-1 overflow-x-auto rounded-full bg-neutral-tint p-1 sm:w-fit">
        {roles.map((r) => (
          <button key={r || 'all'} role="tab" type="button" aria-selected={(filter.role ?? '') === r} onClick={() => update({ role: r })}
            className={cn('min-h-10 shrink-0 rounded-full px-4 text-[14px] font-medium transition-colors',
              (filter.role ?? '') === r ? 'bg-surface text-primary-dark shadow-sm' : 'text-muted hover:text-ink')}>
            {t(`console.roles.${r || 'all'}`)}
          </button>
        ))}
      </div>
      <div className="mb-4 flex flex-wrap gap-2">
        <SearchBox value={filter.q ?? ''} label={t('console.searchUsers')} onSearch={(q) => update({ q })} />
        <FilterSelect className="basis-52" label={t('console.statusFilter')} value={filter.status ?? ''} onChange={(status) => update({ status })}
          options={[{ value: '', label: t('console.anyStatus') }, { value: 'active', label: t('console.user.active') }, { value: 'suspended', label: t('console.user.suspended') }]} />
      </div>
      {list.isPending ? (
        <div className="flex flex-col gap-2">{[0, 1, 2, 3].map((i) => <Skeleton key={i} className="h-18" />)}</div>
      ) : list.isError ? (
        <Card><ErrorState message={list.error.message} onRetry={() => void list.refetch()} /></Card>
      ) : list.data.items.length === 0 ? (
        <Card><EmptyState icon={Users} title={t('console.noUsers')} body={t('console.noResultsBody')} /></Card>
      ) : (
        <Card className={cn('overflow-hidden transition-opacity', list.isPlaceholderData && 'opacity-60')}>
          <ul className="divide-y divide-border/60">
            {list.data.items.map((u) => {
              const isAdmin = u.roles.includes('admin')
              const suspended = u.status === 'suspended'
              return (
                <li key={u.id} className={cn('flex flex-wrap items-center gap-x-4 gap-y-2 px-4 py-3.5 sm:px-5', suspended && 'bg-danger-tint/30')}>
                  <span aria-hidden className="grid size-11 shrink-0 place-items-center rounded-full bg-primary-tint text-[16px] font-semibold text-primary-dark">
                    {(u.businessName ?? u.displayName).charAt(0).toUpperCase()}
                  </span>
                  <div className="min-w-0 flex-1 basis-56">
                    <p className="flex flex-wrap items-center gap-2">
                      <span className="truncate text-[15px] font-semibold text-ink">{u.displayName}</span>
                      {suspended && <StatusPill kind="problem">{t('console.user.suspended')}</StatusPill>}
                    </p>
                    <p className="truncate text-[13px] text-muted">
                      {[u.phone && displayPhone(u.phone), u.email].filter(Boolean).join(' · ') || t('console.noContact')}
                    </p>
                    <ul aria-label={t('console.rolesLabel')} className="mt-1.5 flex flex-wrap gap-1.5">
                      {u.roles.map((r) => <li key={r} className="rounded-full bg-neutral-tint px-2.5 py-0.5 text-[12px] font-medium text-ink">{t(`console.role.${r}`)}</li>)}
                      {u.businessName && (
                        <li className="rounded-full bg-primary-tint px-2.5 py-0.5 text-[12px] font-medium text-primary-dark">
                          {u.businessName}{u.providerStatus && ` · ${t(`review.status.${u.providerStatus}`)}`}
                        </li>
                      )}
                    </ul>
                  </div>
                  <span className="text-[13px] text-muted">{t('console.joined', { day: day(u.createdAt, language) })}</span>
                  {!isAdmin && u.id !== myId && (
                    <Button variant={suspended ? 'secondary' : 'ghost'} size="sm" className={cn('min-h-11', !suspended && 'text-danger hover:bg-danger-tint')}
                      aria-label={t(suspended ? 'console.reinstateName' : 'console.suspendName', { name: u.displayName })} onClick={() => setConfirm(u)}>
                      {suspended ? <RotateCcw aria-hidden /> : <Ban aria-hidden />}{t(suspended ? 'console.reinstate' : 'console.suspend')}
                    </Button>
                  )}
                </li>
              )
            })}
          </ul>
          <Pager page={list.data.page} pageSize={list.data.pageSize} total={list.data.total} onPage={(page) => update({ page })} />
        </Card>
      )}

      <Dialog open={!!confirm} onOpenChange={(o) => !o && setConfirm(null)}
        title={t(confirm?.status === 'suspended' ? 'console.reinstateTitle' : 'console.suspendTitle', { name: confirm?.displayName ?? '' })}
        description={t(confirm?.status === 'suspended' ? 'console.reinstateBody' : confirm?.providerStatus === 'verified' ? 'console.suspendProviderBody' : 'console.suspendBody')}
        footer={<>
          <Button variant="ghost" onClick={() => setConfirm(null)}>{t('common.cancel')}</Button>
          <Button variant={confirm?.status === 'suspended' ? 'primary' : 'danger'} disabled={change.isPending} onClick={() => confirm && change.mutate(confirm)}>
            {change.isPending && <Spinner />}{t(confirm?.status === 'suspended' ? 'console.reinstate' : 'console.suspend')}
          </Button>
        </>}>
        {change.error && <p role="alert" className="text-[14px] text-danger">{change.error.message}</p>}
      </Dialog>
    </div>
  )
}
