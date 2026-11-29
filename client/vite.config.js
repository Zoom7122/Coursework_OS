import { defineConfig, loadEnv } from 'vite'
import vue from '@vitejs/plugin-vue'

/** Converts the configured WebSocket address into its matching HTTP API origin. */
function getBackendOrigin(websocketUrl) {
  if (!websocketUrl) return 'http://localhost:5000'

  const endpoint = new URL(websocketUrl)
  const httpProtocol = endpoint.protocol === 'wss:' ? 'https:' : endpoint.protocol === 'ws:' ? 'http:' : null
  if (!httpProtocol) throw new Error('VITE_WS_URL must use ws:// or wss://.')
  endpoint.protocol = httpProtocol
  return endpoint.origin
}

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), '')
  const backendOrigin = getBackendOrigin(env.VITE_WS_URL)

  return {
    plugins: [vue()],
    server: {
      proxy: {
        '/api': { target: backendOrigin, changeOrigin: true },
      },
    },
  }
})
