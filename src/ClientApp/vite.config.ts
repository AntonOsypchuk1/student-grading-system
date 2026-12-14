import {defineConfig, loadEnv} from 'vite'
import react from '@vitejs/plugin-react'

// https://vite.dev/config/
export default defineConfig(({mode}) => {
  const {SGS_API_PROXY_TARGET} = loadEnv(mode, process.cwd(), 'SGS_')

  return {
    plugins: [react()],
    optimizeDeps: {
      include: ['react-pdf', 'pdfjs-dist/build/pdf.worker.entry'],
    },
    server: {
      port: 5173,
      host: true,
      proxy: {
        '/api': {
          target: SGS_API_PROXY_TARGET || 'https://localhost:7248',
          secure: false,
          changeOrigin: true
        },
      },
    },
  }
})
