import { isDetailsProblem } from './problem-places';

describe('problem places', () => {
  it("tells a problem with the citation's own details from one with a row or a text", () => {
    expect(['source', 'recordDate', 'repositories'].every(isDetailsProblem)).toBe(true);
    expect(['name:3', 'fact:2:date', 'family:1', 'text:en', 'text:transcription'].some(isDetailsProblem)).toBe(false);
  });
});
