/** 按路径段编码，保留目录分隔符；避免 #、?、% 被 URL 解析层提前消费。 */
export function encodePathSegments(path: string): string {
  return path.split('/').map(segment => encodeURIComponent(segment)).join('/')
}
