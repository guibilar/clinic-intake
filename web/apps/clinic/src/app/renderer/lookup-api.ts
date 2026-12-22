import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { LookupResults } from '@clinic-intake/api-client';
import { Observable } from 'rxjs';

/** The API answers in less than two seconds. After this time, the connection is the problem. */
const timeout = 4000;

@Injectable({ providedIn: 'root' })
export class LookupApi {
  private readonly http = inject(HttpClient);

  /** Who stops listening also stops the request. */
  medications(q: string): Observable<LookupResults> {
    return this.http.get<LookupResults>('/api/lookups/medications', { params: { q }, timeout });
  }
}
