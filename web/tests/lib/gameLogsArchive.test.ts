import { describe, it, expect, vi, beforeEach } from 'vitest';
import { api } from '@/lib/api';
import { archiveSummary, getGameLogsArchive } from '@/lib/gameLogsArchive';

describe('game logs archive', () => {
  beforeEach(() => {
    vi.restoreAllMocks();
  });

  it('reads the archive and its download link from the Registry API', async () => {
    const get = vi.spyOn(api, 'get').mockResolvedValue({
      data: {
        success: true,
        fileName: 'tfmstats-game-logs-2026-12-06.zip',
        sizeInBytes: 13357642109,
        createdAt: '2026-12-06T23:10:09+00:00',
        downloadUrl: 'https://example.blob.core.windows.net/archives/tfmstats-game-logs-2026-12-06.zip?sig=x',
        expiresAt: '2026-12-09T10:00:00+00:00',
      },
    });

    const archive = await getGameLogsArchive();

    expect(get).toHaveBeenCalledWith('/api/game-logs-archive');
    expect(archive).toEqual({
      fileName: 'tfmstats-game-logs-2026-12-06.zip',
      sizeInBytes: 13357642109,
      createdAt: '2026-12-06T23:10:09+00:00',
      downloadUrl: 'https://example.blob.core.windows.net/archives/tfmstats-game-logs-2026-12-06.zip?sig=x',
    });
  });

  it('has no archive when the API reports none or gives no link', async () => {
    vi.spyOn(api, 'get').mockResolvedValue({ data: { success: false, error: 'No game logs archive found' } });
    expect(await getGameLogsArchive()).toBeNull();

    vi.spyOn(api, 'get').mockResolvedValue({ data: { success: true, fileName: 'x.zip' } });
    expect(await getGameLogsArchive()).toBeNull();
  });

  it('summarises build date and size', () => {
    const archive = { fileName: 'x.zip', sizeInBytes: 13357642109, createdAt: '2026-12-06T23:10:09+00:00', downloadUrl: 'u' };
    expect(archiveSummary(archive)).toBe('Updated 6 Dec 2026 • 12.4 GB');
    expect(archiveSummary({ ...archive, createdAt: null })).toBe('12.4 GB');
  });
});
