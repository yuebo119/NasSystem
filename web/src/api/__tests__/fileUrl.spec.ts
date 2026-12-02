import { beforeEach, describe, expect, it, vi } from 'vitest'

const httpGet = vi.hoisted(() => vi.fn())
vi.mock('@/api/http', () => ({ default: { get: httpGet, post: vi.fn() } }))

import { fileApi } from '@/api/file'
import { publicShareApi } from '@/api/fileShare'

describe('文件与分享路径编码', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    httpGet.mockResolvedValue({ success: true, data: null, timestamp: '' })
  })

  it('浏览、详情、下载与缩略图按段编码保留字符', async () => {
    const path = '/docs/report#final?.txt'
    await fileApi.getDirectory(path)
    await fileApi.getFileInfo(path)

    expect(httpGet.mock.calls[0][0]).toBe('/files/browse/docs/report%23final%3F.txt')
    expect(httpGet.mock.calls[1][0]).toBe('/files/info/docs/report%23final%3F.txt')
    expect(fileApi.getDownloadUrl(path)).toBe('/api/v1/files/download/docs/report%23final%3F.txt')
    expect(fileApi.getThumbnailUrl(path)).toBe('/api/v1/thumbnails/docs/report%23final%3F.txt?width=150&height=150')
  })

  it('公开分享子路径与令牌分别编码', () => {
    const url = publicShareApi.getDownloadUrl('a/b', 'x+y&z', '/dir/a#b?.txt')
    expect(url).toBe('/api/v1/public-shares/a%2Fb/download/dir/a%23b%3F.txt?token=x%2By%26z')
  })
})
