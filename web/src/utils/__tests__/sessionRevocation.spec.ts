import { describe, expect, it, vi } from 'vitest'
import { notifySessionRevoked, registerSessionRevokedHandler } from '@/utils/sessionRevocation'

describe('sessionRevocation', () => {
  it('撤销事件调用注册处理器', () => {
    const handler = vi.fn()
    registerSessionRevokedHandler(handler)
    notifySessionRevoked()
    expect(handler).toHaveBeenCalledOnce()
    registerSessionRevokedHandler(null)
  })

  it('无处理器时派发浏览器事件作为兜底', () => {
    const listener = vi.fn()
    window.addEventListener('nas:session-revoked', listener)
    notifySessionRevoked()
    expect(listener).toHaveBeenCalledOnce()
    window.removeEventListener('nas:session-revoked', listener)
  })
})
