import { create } from 'zustand'

type Theme = 'light' | 'dark'
const KEY = 'bcshrs-theme' // same key as the Laravel app

function initial(): Theme {
  const t = document.documentElement.getAttribute('data-theme')
  return t === 'dark' ? 'dark' : 'light'
}

export const useTheme = create<{ theme: Theme; toggle: () => void }>((set, get) => ({
  theme: initial(),
  toggle: () => {
    const next: Theme = get().theme === 'dark' ? 'light' : 'dark'
    document.documentElement.setAttribute('data-theme', next)
    try { localStorage.setItem(KEY, next) } catch { /* ignore */ }
    set({ theme: next })
  },
}))
