import i18n from 'i18next'
import { initReactI18next } from 'react-i18next'
import en from './en.json'
import km from './km.json'
import type { Language } from '@/lib/format'

const storageKey = 'camcare.language'

/** The language saved on this browser, else the browser's own if it is Khmer, else English. */
export function initialLanguage(): Language {
  try {
    const saved = localStorage.getItem(storageKey)
    if (saved === 'en' || saved === 'km') return saved
  } catch {
    // Storage can be blocked (private mode): fall through.
  }
  return navigator.language.toLowerCase().startsWith('km') ? 'km' : 'en'
}

/** Whether someone picked a language on this browser (then it wins over the account's saved one). */
export function hasSavedLanguage() {
  try {
    return localStorage.getItem(storageKey) !== null
  } catch {
    return false
  }
}

export function setLanguage(language: Language) {
  void i18n.changeLanguage(language)
  try {
    localStorage.setItem(storageKey, language)
  } catch {
    // Not saved, but the change still applies until the page closes.
  }
}

// Khmer text gets its own font and line height through the html lang attribute (see index.css).
i18n.on('languageChanged', (language) => {
  document.documentElement.lang = language
})

void i18n.use(initReactI18next).init({
  resources: { en: { translation: en }, km: { translation: km } },
  lng: initialLanguage(),
  fallbackLng: 'en',
  interpolation: { escapeValue: false }, // React already escapes
  returnNull: false,
})
document.documentElement.lang = i18n.language

export default i18n
