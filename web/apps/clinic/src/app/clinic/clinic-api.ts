import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { ClinicResponse, ResponseSummary, Review } from '@clinic-intake/api-client';
import { firstValueFrom } from 'rxjs';
import { Page } from '../staff/paged-list';

export interface ResponseFilter {
  /** The ID of a form. */
  readonly form?: string;
  /** Points in time, because only the browser knows when a day starts for the clinician. */
  readonly from?: string;
  readonly before?: string;
  readonly flag?: string;
}

const PATH = '/api/clinic/responses';
const timeout = 15_000;

/** Submitted responses. The server writes each read of one response to the audit log, so ask only for what is shown. */
@Injectable({ providedIn: 'root' })
export class ClinicApi {
  private readonly http = inject(HttpClient);

  /** The response that the clinician opened from the list, for the way back. */
  opened: { readonly id: string; readonly shown: number; readonly filter: string } | null = null;

  list(filter: ResponseFilter, cursor?: string): Promise<Page<ResponseSummary>> {
    let params = new HttpParams();
    for (const [name, value] of Object.entries({ ...filter, cursor })) {
      if (value) params = params.set(name, value);
    }
    return firstValueFrom(this.http.get<Page<ResponseSummary>>(PATH, { params, timeout }));
  }

  read(id: string): Promise<ClinicResponse> {
    return firstValueFrom(this.http.get<ClinicResponse>(pathOf(id), { timeout }));
  }

  review(id: string): Promise<Review> {
    return firstValueFrom(this.http.post<Review>(`${pathOf(id)}/review`, null, { timeout }));
  }

  /** A FHIR R4 QuestionnaireResponse as JSON. */
  async export(id: string): Promise<string> {
    const resource = this.http.get<object>(`${pathOf(id)}/fhir`, { timeout });
    return JSON.stringify(await firstValueFrom(resource), null, 2);
  }
}

/** The ID comes from the address of the page, so it can contain anything. */
function pathOf(id: string): string {
  return `${PATH}/${encodeURIComponent(id)}`;
}
