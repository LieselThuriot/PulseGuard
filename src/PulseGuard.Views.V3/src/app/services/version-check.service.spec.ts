import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { NgbModal } from '@ng-bootstrap/ng-bootstrap';
import { vi } from 'vitest';
import { VersionCheckService } from './version-check.service';
import { UpdateAvailableDialogComponent } from '../components/update-available-dialog/update-available-dialog.component';
import { VERSION_POLL_INTERVAL_MS } from '../constants';

describe('VersionCheckService', () => {
  let service: VersionCheckService;
  let httpTesting: HttpTestingController;
  let modalOpenSpy: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    vi.useFakeTimers();
    modalOpenSpy = vi.fn();

    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: NgbModal, useValue: { open: modalOpenSpy } },
      ],
    });

    httpTesting = TestBed.inject(HttpTestingController);
    service = TestBed.inject(VersionCheckService);
  });

  afterEach(() => {
    service.ngOnDestroy();
    httpTesting.verify();
    vi.useRealTimers();
  });

  async function flushMicrotasks(): Promise<void> {
    for (let i = 0; i < 5; i++) {
      await Promise.resolve();
    }
  }

  it('should not open update modal when version remains unchanged', async () => {
    service.start();
    httpTesting.expectOne('version').flush({ version: '1.0.0' });
    await flushMicrotasks();

    vi.advanceTimersByTime(VERSION_POLL_INTERVAL_MS);
    httpTesting.expectOne('version').flush({ version: '1.0.0' });
    await flushMicrotasks();

    expect(modalOpenSpy).not.toHaveBeenCalled();
  });

  it('should open update modal once when a new version is detected', async () => {
    service.start();
    httpTesting.expectOne('version').flush({ version: '1.0.0' });
    await flushMicrotasks();

    vi.advanceTimersByTime(VERSION_POLL_INTERVAL_MS);
    httpTesting.expectOne('version').flush({ version: '1.1.0' });
    await flushMicrotasks();

    expect(modalOpenSpy).toHaveBeenCalledTimes(1);
    expect(modalOpenSpy).toHaveBeenCalledWith(UpdateAvailableDialogComponent, {
      backdrop: 'static',
      keyboard: false,
      centered: true,
    });

    vi.advanceTimersByTime(VERSION_POLL_INTERVAL_MS);
    httpTesting.expectOne('version').flush({ version: '1.2.0' });
    await flushMicrotasks();

    expect(modalOpenSpy).toHaveBeenCalledTimes(1);
  });

  it('should ignore HTTP errors during version check', async () => {
    service.start();
    httpTesting.expectOne('version').flush({ version: '1.0.0' });
    await flushMicrotasks();

    vi.advanceTimersByTime(VERSION_POLL_INTERVAL_MS);
    httpTesting.expectOne('version').error(new ProgressEvent('error'));
    await flushMicrotasks();

    expect(modalOpenSpy).not.toHaveBeenCalled();
  });

  it('should stop polling on ngOnDestroy', async () => {
    service.start();
    httpTesting.expectOne('version').flush({ version: '1.0.0' });
    await flushMicrotasks();

    service.ngOnDestroy();
    vi.advanceTimersByTime(VERSION_POLL_INTERVAL_MS * 2);
    httpTesting.expectNone('version');
  });
});
