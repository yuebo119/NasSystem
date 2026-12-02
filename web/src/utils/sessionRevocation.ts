let sessionRevokedHandler: (() => void) | null = null

/** 注册会话撤销回调；独立于 signalr，避免组件测试替身遗漏导出。 */
export function registerSessionRevokedHandler(handler: (() => void) | null) {
  sessionRevokedHandler = handler
}

export function notifySessionRevoked() {
  if (sessionRevokedHandler) sessionRevokedHandler()
  else window.dispatchEvent(new Event('nas:session-revoked'))
}
