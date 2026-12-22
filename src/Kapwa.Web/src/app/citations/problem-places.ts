import { tabOfTextProblem } from './citation-form';

/** Whether a key of `problems` is about the citation's own details: its source, record date or repositories. */
export function isDetailsProblem(problemKey: string): boolean {
  return !['name:', 'fact:', 'family:'].some((row) => problemKey.startsWith(row)) && !isTextProblem(problemKey);
}

/** Whether a key of `problems` is about the transcription or a translation, which sit in the record pane. */
export function isTextProblem(problemKey: string): boolean {
  return tabOfTextProblem(problemKey) !== null;
}
