import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { BehaviorSubject, Observable, firstValueFrom, fromEvent, of, retry, takeUntil, throwError, timer } from 'rxjs';
import { environment } from '../../../../environments/environment';
import { Item } from '../../models/Item.model';
import { ItemCreateRequest } from '../../models/item-create-request';
import { switchMap } from 'rxjs/operators';
import { TypeOfItem } from '../../models/enums/TypeOfItem.enum';
@Injectable({
  providedIn: 'root',
})
export class ItemService {
  private http = inject(HttpClient);
  private apiUrl = environment.apiUrl;

  public currentFolderId$ = new BehaviorSubject<string | null>(null);
  
  public refresh$ = new BehaviorSubject<void>(undefined);

  public refresh() {
    const currentId = this.currentFolderId$.value;
    this.currentFolderId$.next(currentId);
  }

  getCurrentFolderFiles(): Observable<Item[]> {
    return this.currentFolderId$.pipe(
      switchMap(folderId => {
        if (folderId) {
          return this.getChildren(folderId);
        } else {
          return this.getItemFromRoot();
        }
      })
    );
  }
  goUp() {
    const currentId = this.currentFolderId$.value;
    if (!currentId) return;

    this.getParentFolder(currentId).subscribe({
      next: (parent) => this.setCurrentFolder(parent?.id || null),
      error: () => this.setCurrentFolder(null)
    });
  }

  setCurrentFolder(folderId: string | null) {
    this.currentFolderId$.next(folderId);
    this.refresh();
  }

  async uploadFileFlow(
    file: File,
    signal: AbortSignal,
    onProgress: (percent: number) => void,
    onCompleteStarted: () => void,
  ): Promise<boolean> {
    const contentType = file.type || 'application/octet-stream';
    const start = await firstValueFrom(this.http.post<{
      fileId: string; uploadId: string; partSize: number;
    }>(`${this.apiUrl}/files/multipart`, {
      name: file.name,
      parentId: this.currentFolderId$.value,
      totalSize: file.size,
      contentType,
    }));

    const sessionUrl = `${this.apiUrl}/storage/uploads/${start.uploadId}`;
    const parts: { partNumber: number; etag: string }[] = [];
    const cancelled = fromEvent(signal, 'abort');
    let completing = false;

    try {
      signal.throwIfAborted();
      const partCount = Math.max(1, Math.ceil(file.size / start.partSize));
      for (let partNumber = 1; partNumber <= partCount; partNumber++) {
        signal.throwIfAborted();
        const offset = (partNumber - 1) * start.partSize;
        const end = Math.min(offset + start.partSize, file.size);
        const response = await firstValueFrom(this.http.put<{ etag: string }>(
          `${sessionUrl}/parts/${partNumber}`,
          file.slice(offset, end),
          { headers: new HttpHeaders({ 'Content-Type': 'application/octet-stream' }) },
        ).pipe(retry({ count: 2, delay: this.retryUpload }), takeUntil(cancelled)));

        parts.push({ partNumber, etag: response.etag });
        onProgress(Math.min(99, Math.floor((end / (file.size || 1)) * 100)));
      }

      signal.throwIfAborted();
      completing = true;
      onCompleteStarted();
      await firstValueFrom(this.http.post(`${sessionUrl}/complete`, {
        parts, totalSize: file.size, contentType,
      }).pipe(retry({ count: 2, delay: this.retryUpload })));
    } catch (error) {
      const rejected = error instanceof HttpErrorResponse && error.status >= 400 && error.status < 500;
      if (!completing || rejected) {
        await firstValueFrom(this.http.delete(sessionUrl).pipe(retry({ count: 2, delay: this.retryUpload })));
      }
      if (!signal.aborted) throw error;
      this.refresh();
      return false;
    }

    onProgress(100);
    await firstValueFrom(this.http.get(`${this.apiUrl}/files/${start.fileId}`).pipe(
      retry({
        count: 20,
        delay: (error: HttpErrorResponse) => error.status === 404 ? timer(1000) : throwError(() => error),
      }),
    ));
    this.refresh();
    return true;
  }

  private retryUpload(error: HttpErrorResponse, attempt: number) {
    return error.status === 0 || error.status >= 500 ? timer(attempt * 500) : throwError(() => error);
  }

  getItemFromRoot(): Observable<Item[]> {
    return this.http.get<Item[]>(`${this.apiUrl}/items`);
  }

searchItems(query: string): Observable<Item[]> {
  if (!query || !query.trim()) {
    return of([]); 
  }
  
  return this.http.get<Item[]>(`${this.apiUrl}/items`, {
    params: { search: query }
  });
}

  getParentFolder(itemId: string): Observable<Item> {
    return this.http.get<Item>(`${this.apiUrl}/items/${itemId}/parent`);
  }
  

  async uploadFile(request: ItemCreateRequest): Promise<string> {
    const response = await firstValueFrom(
      this.http.post<{ url: string }>(`${this.apiUrl}/files/`, request)
    );
    this.refresh();
    return response.url; 
  }

  public async getDownloadUrl(fileId: string): Promise<string> {
    const response = await firstValueFrom(
      this.http.get<{ downloadUrl: string }>(`${this.apiUrl}/files/${fileId}`)
    );
    return response.downloadUrl;
  }

  getChildren(folderId: string): Observable<Item[]> {
    return this.http.get<Item[]>(`${this.apiUrl}/folders/${folderId}/items`);
  }

  async deleteFile(fileId: string): Promise<void> {
    await firstValueFrom(
      this.http.delete<void>(`${this.apiUrl}/files/${fileId}`)
    );
    this.refresh();
  }

  async createFolder(folder: ItemCreateRequest): Promise<void> {
    await firstValueFrom(
      this.http.post<void>(`${this.apiUrl}/folders`, folder)
    );
    this.refresh();
  }

  async deleteFolder(folderId: string): Promise<void> {
    await firstValueFrom(
      this.http.delete<void>(`${this.apiUrl}/folders/${folderId}`)
    );
    this.refresh();
  }
}