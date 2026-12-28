/// <reference types="vitest/config" />
import { fileURLToPath, URL } from 'node:url'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'
import { defineConfig } from 'vite'
import { VitePWA } from 'vite-plugin-pwa'

// The backend from `docker compose up` (camcare-backend). In development the browser only ever talks to this dev
// server, which passes /api and /hubs on, so the sign-in cookie stays on one address (same origin) like in production.
const backend = process.env.CAMCARE_API ?? 'http://localhost:8080'

export default defineConfig({
  plugins: [
    react(),
    tailwindcss(),
    VitePWA({
      registerType: 'prompt',
      includeAssets: ['favicon.svg', 'apple-touch-icon.png'],
      manifest: {
        name: 'CamCare for Providers',
        short_name: 'CamCare',
        description: 'Manage CamCare bookings, quotations and chats from your phone or computer.',
        lang: 'en',
        theme_color: '#2F62F0',
        background_color: '#F4F7FD',
        display: 'standalone',
        start_url: '/',
        icons: [
          { src: 'icon-192.png', sizes: '192x192', type: 'image/png' },
          { src: 'icon-512.png', sizes: '512x512', type: 'image/png' },
          { src: 'icon-maskable-512.png', sizes: '512x512', type: 'image/png', purpose: 'maskable' },
        ],
      },
      workbox: {
        // Only the app itself is cached. Bookings, chats and payments always come fresh from the API.
        navigateFallbackDenylist: [/^\/api\//, /^\/hubs\//],
        runtimeCaching: [],
        // Providers don't keep the admin pages on their phone; an admin's browser loads them when they are opened.
        globIgnores: ['**/adminArea-*.js'],
      },
    }),
  ],
  resolve: {
    alias: { '@': fileURLToPath(new URL('./src', import.meta.url)) },
  },
  server: {
    port: 5173,
    proxy: {
      '/api': { target: backend, changeOrigin: true },
      '/hubs': { target: backend, changeOrigin: true, ws: true },
    },
  },
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    css: false,
  },
})
