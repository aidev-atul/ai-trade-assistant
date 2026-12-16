import packageConfig from '../package.json'

export const appConfig = {
  version: import.meta.env.VITE_APP_VERSION || packageConfig.version,
} as const
