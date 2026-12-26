import { describe, expect, it } from 'vitest';
import { isHeicChatPhoto } from './heicChatPhoto';

describe('isHeicChatPhoto', () => {
  it('узнаёт HEIC и HEIF по MIME', () => {
    expect(isHeicChatPhoto({ type: 'image/heic' })).toBe(true);
    expect(isHeicChatPhoto({ type: 'image/heif' })).toBe(true);
    expect(isHeicChatPhoto({ type: 'image/heic-sequence' })).toBe(true);
    expect(isHeicChatPhoto({ type: 'image/heif-sequence' })).toBe(true);
    expect(isHeicChatPhoto({ type: 'image/jpeg', name: 'море.heic' })).toBe(false);
  });

  it('узнаёт HEIC и HEIF по расширению, если MIME пустой или octet-stream', () => {
    expect(isHeicChatPhoto({ type: '', name: 'кадр.heic' })).toBe(true);
    expect(isHeicChatPhoto({ type: '', name: 'кадр.HEIF' })).toBe(true);
    expect(isHeicChatPhoto({ type: 'application/octet-stream', name: 'кадр.heic' })).toBe(true);
    expect(isHeicChatPhoto({ type: 'application/octet-stream', name: 'кадр.heif' })).toBe(true);
    expect(isHeicChatPhoto({ type: '', name: 'кадр.jpg' })).toBe(false);
    expect(isHeicChatPhoto({ type: 'application/pdf', name: 'кадр.heic' })).toBe(false);
  });
});
