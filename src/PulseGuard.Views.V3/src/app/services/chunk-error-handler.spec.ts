import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { ChunkErrorHandler } from './chunk-error-handler';
import { VersionCheckService } from './version-check.service';

describe('ChunkErrorHandler', () => {
  let handler: ChunkErrorHandler;
  let versionCheck: { showUpdateModal: ReturnType<typeof vi.fn> };
  let consoleErrorSpy: ReturnType<typeof vi.spyOn>;

  beforeEach(() => {
    versionCheck = { showUpdateModal: vi.fn() };
    consoleErrorSpy = vi.spyOn(console, 'error').mockImplementation(() => undefined);

    TestBed.configureTestingModule({
      providers: [
        ChunkErrorHandler,
        { provide: VersionCheckService, useValue: versionCheck },
      ],
    });

    handler = TestBed.inject(ChunkErrorHandler);
  });

  afterEach(() => {
    consoleErrorSpy.mockRestore();
  });

  it('should show the update modal for ChunkLoadError by name', () => {
    const error = new Error('boom');
    error.name = 'ChunkLoadError';

    handler.handleError(error);

    expect(versionCheck.showUpdateModal).toHaveBeenCalledTimes(1);
    expect(consoleErrorSpy).not.toHaveBeenCalled();
  });

  it.each([
    'Loading chunk 42 failed.',
    'Failed to fetch dynamically imported module: https://example.test/main.js',
    'error loading dynamically imported module',
  ])('should show the update modal for chunk message "%s"', (message) => {
    handler.handleError(new Error(message));

    expect(versionCheck.showUpdateModal).toHaveBeenCalledTimes(1);
    expect(consoleErrorSpy).not.toHaveBeenCalled();
  });

  it('should log other errors to the console', () => {
    const error = new Error('Something else broke');

    handler.handleError(error);

    expect(versionCheck.showUpdateModal).not.toHaveBeenCalled();
    expect(consoleErrorSpy).toHaveBeenCalledWith(error);
  });

  it('should log non-Error values without showing the update modal', () => {
    handler.handleError('Loading chunk 1 failed.');

    expect(versionCheck.showUpdateModal).not.toHaveBeenCalled();
    expect(consoleErrorSpy).toHaveBeenCalledWith('Loading chunk 1 failed.');
  });
});
