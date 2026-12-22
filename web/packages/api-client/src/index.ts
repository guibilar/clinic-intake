import type { components } from './schema';

type Schemas = components['schemas'];

export type Workspace = Schemas['WorkspaceResponse'];
export type FormSummary = Schemas['FormSummary'];
export type StartRequest = Schemas['StartRequest'];
export type AnswersRequest = Schemas['AnswersRequest'];
export type IntakeResponse = Schemas['ResponseView'];
export type Problem = Schemas['ProblemDetails'];
