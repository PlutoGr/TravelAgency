import { describe, expect, it } from 'vitest';
import {
  CHAT_ATTACHMENT_MAX_BYTES,
  coverMediaFileId,
  formatByteSize,
  guessAttachmentKind,
  localAttachmentProblem,
  manageMediaFileUrl,
  mediaFeedPreviewLargeUrl,
  mediaFeedPreviewSrcSet,
  mediaFeedPreviewUrl,
  mediaImageUrl,
  mediaOriginalUrl,
  mediaSrcSet,
  resolveTourMedia,
  showsRasterPreview,
} from './media';

const FILE = '11111111-1111-1111-1111-111111111111';

describe('media urls', () => {
  it('builds public size urls and a srcset that is not wider than the variant', () => {
    expect(mediaImageUrl(FILE, 'w800')).toBe(`/api/v1/media/files/${FILE}/w800`);
    expect(mediaSrcSet(FILE, 'w800')).toContain('w200');
    expect(mediaSrcSet(FILE, 'w800')).toContain('w800');
    expect(mediaSrcSet(FILE, 'w800')).not.toContain('w1600');
  });

  it('uses w800 for catalog cards and renders nothing without a file id', () => {
    const card = resolveTourMedia(FILE, 'card');
    expect(card?.src).toBe(mediaImageUrl(FILE, 'w800'));
    expect(card?.srcSet).toContain('w1600');
    expect(resolveTourMedia(null, 'gallery')).toBeNull();
    expect(resolveTourMedia(undefined, 'thumb')).toBeNull();
  });

  it('reserves a 16:9 box for the gallery frame', () => {
    const gallery = resolveTourMedia(FILE, 'gallery');
    expect(gallery?.width).toBe(1600);
    expect(gallery?.height).toBe(900);
    expect(resolveTourMedia(FILE, 'thumb')?.height).toBe(150);
  });

  it('builds a manage preview from the file id', () => {
    const src = manageMediaFileUrl(FILE, 'w200');
    expect(src).toBe(`/api/v1/media/manage/files/${FILE}/w200`);
    expect(src).not.toContain('/media/files/');
  });

  it('builds chat attachment urls from the file id only', () => {
    expect(mediaOriginalUrl(FILE)).toBe(`/api/v1/media/${FILE}`);
    expect(mediaFeedPreviewUrl(FILE)).toBe(`/api/v1/media/${FILE}/preview`);
    expect(mediaFeedPreviewLargeUrl(FILE)).toBe(`/api/v1/media/${FILE}/preview?size=feed-lg`);
    expect(mediaFeedPreviewSrcSet(FILE)).toBe(
      `/api/v1/media/${FILE}/preview 200w, /api/v1/media/${FILE}/preview?size=feed-lg 800w`,
    );
    expect(mediaOriginalUrl(FILE)).not.toContain('minio');
  });

  it('rejects an empty file and a file over 25 MiB before upload', () => {
    expect(localAttachmentProblem({ size: 0 })).toBe('Пустой файл.');
    expect(localAttachmentProblem({ size: CHAT_ATTACHMENT_MAX_BYTES })).toBeNull();
    expect(localAttachmentProblem({ size: CHAT_ATTACHMENT_MAX_BYTES + 1 })).toBe('Файл больше 25 МБ.');
    expect(formatByteSize(CHAT_ATTACHMENT_MAX_BYTES)).toBe('25 МБ');
    expect(formatByteSize(1536)).toBe('1,5 КБ');
    expect(guessAttachmentKind('image/png')).toBe('image');
    expect(guessAttachmentKind('image/svg+xml')).toBe('file');
    expect(showsRasterPreview({ kind: 'image', contentType: 'image/svg+xml', scanStatus: 'clean' })).toBe(false);
    expect(showsRasterPreview({ kind: 'image', contentType: 'image/jpeg', scanStatus: 'pending' })).toBe(false);
    expect(showsRasterPreview({ kind: 'image', contentType: 'image/jpeg', scanStatus: 'clean' })).toBe(true);
  });

  it('reads the cover id and ignores a missing photo list', () => {
    expect(coverMediaFileId({ coverMediaFileId: FILE, images: [] })).toBe(FILE);
    expect(coverMediaFileId({ images: [{ mediaFileId: FILE, isCover: true }] })).toBe(FILE);
    expect(coverMediaFileId({})).toBeNull();
  });
});
