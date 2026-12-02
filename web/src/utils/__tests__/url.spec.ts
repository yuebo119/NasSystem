import { describe, expect, it } from 'vitest'
import { encodePathSegments } from '@/utils/url'

describe('encodePathSegments', () => {
  it('保留目录层级并编码每段保留字符', () => {
    expect(encodePathSegments('/docs/report#final?.pdf')).toBe('/docs/report%23final%3F.pdf')
  })

  it('百分号只编码一次，服务端可还原为字面百分号', () => {
    expect(encodePathSegments('/a%2Fb.txt')).toBe('/a%252Fb.txt')
  })

  it('中文、空格与根路径保持正确', () => {
    expect(encodePathSegments('/资料 文件.txt')).toBe('/%E8%B5%84%E6%96%99%20%E6%96%87%E4%BB%B6.txt')
    expect(encodePathSegments('/')).toBe('/')
  })
})
