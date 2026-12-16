import { Slot } from '@radix-ui/react-slot'
import { cva, type VariantProps } from 'class-variance-authority'
import type { ComponentProps } from 'react'
import { cn } from '@/lib/utils'

/** Buttons from the design system: at least 44px tall for touch, with a visible pressed state. */
export const buttonVariants = cva(
  'inline-flex items-center justify-center gap-2 whitespace-nowrap rounded-[var(--radius-control)] font-semibold transition-colors duration-150 select-none disabled:pointer-events-none disabled:bg-disabled disabled:text-muted disabled:border-transparent [&_svg]:size-[18px] [&_svg]:shrink-0',
  {
    variants: {
      variant: {
        primary: 'bg-primary text-white hover:bg-primary-dark active:bg-primary-dark',
        secondary: 'border border-primary bg-surface text-primary-dark hover:bg-primary-tint active:bg-primary-tint',
        ghost: 'text-ink hover:bg-neutral-tint active:bg-neutral-tint',
        danger: 'bg-danger text-white hover:bg-[#8f1c13]',
        link: 'text-primary-dark underline-offset-4 hover:underline disabled:bg-transparent',
      },
      size: {
        md: 'min-h-11 px-5 text-[15px]',
        sm: 'min-h-9 px-3 text-[13px]',
        icon: 'size-11',
      },
    },
    // Text links keep a 44px tall tap area but no side padding, so they line up with the text around them.
    compoundVariants: [{ variant: 'link', class: 'px-0' }],
    defaultVariants: { variant: 'primary', size: 'md' },
  },
)

export type ButtonProps = ComponentProps<'button'> & VariantProps<typeof buttonVariants> & { asChild?: boolean }

export function Button({ className, variant, size, asChild = false, type, ...props }: ButtonProps) {
  const Component = asChild ? Slot : 'button'
  return (
    <Component
      className={cn(buttonVariants({ variant, size }), className)}
      {...(asChild ? {} : { type: type ?? 'button' })}
      {...props}
    />
  )
}
