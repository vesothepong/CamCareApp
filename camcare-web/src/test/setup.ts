import { configure } from '@testing-library/react'
import '@testing-library/jest-dom/vitest'
import { cleanup } from '@testing-library/react'
import { afterEach } from 'vitest'

// Remove what each test drew, so the next test starts with an empty page.
afterEach(() => {
  cleanup()
  localStorage.clear()
})

// Pages are loaded when they are opened, which takes a moment longer on a busy computer.
configure({ asyncUtilTimeout: 5_000 })
