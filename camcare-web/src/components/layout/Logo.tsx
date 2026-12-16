export function Logo({ area }: { area?: string }) {
  return (
    <span className="flex items-center gap-2.5">
      <img src="/favicon.svg" alt="" className="size-9 rounded-[10px]" />
      <span className="flex flex-col leading-tight">
        <span className="text-[17px] font-semibold text-ink">CamCare</span>
        {area && <span className="text-xs font-medium text-muted">{area}</span>}
      </span>
    </span>
  )
}
