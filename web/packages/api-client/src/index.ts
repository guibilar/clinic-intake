import type { components } from './schema';

type Schemas = components['schemas'];

export type Workspace = Schemas['WorkspaceResponse'];
export type FormSummary = Schemas['FormSummary'];
export type StartRequest = Schemas['StartRequest'];
export type AnswersRequest = Schemas['AnswersRequest'];
export type IntakeResponse = Schemas['ResponseView'];
export type Problem = Schemas['ProblemDetails'];

export type Staff = Schemas['StaffView'];
export type AdminForm = Schemas['AdminForm'];
export type AdminSection = Schemas['AdminSection'];
export type DraftContent = Schemas['DraftContent'];
export type DefinitionError = Schemas['DefinitionError'];
export type FormVersion = Schemas['FormVersionSummary'];
export type SectionVersion = Schemas['SectionVersionSummary'];
export type PublishedVersion = Schemas['PublishedVersion'];
export type DependentForm = Schemas['DependentForm'];
export type AuditEntry = Schemas['AuditEntryView'];

export type ResponseSummary = Schemas['ResponseSummary'];
export type ClinicResponse = Schemas['ClinicResponse'];
export type Review = Schemas['Review'];
export type Delivery = Schemas['DeliveryView'];
export type IntegrationsState = Schemas['IntegrationsState'];
export type LookupResult = Schemas['LookupResult'];
export type LookupResults = Schemas['LookupResults'];

export type ClientReport = Schemas['ClientReport'];
export type ClientError = Schemas['ClientError'];
export type ClientVital = Schemas['ClientVital'];
