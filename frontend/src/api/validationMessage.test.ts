import { describe, expect, it } from 'vitest';
import { validationMessage } from './client';

describe('validationMessage', () => {
  it('lists the field messages from an ASP.NET validation problem', () => {
    const problem = {
      title: 'One or more validation errors occurred.',
      status: 400,
      errors: {
        IntelligenceAnalyst: ['IntelligenceAnalyst must be picked from the Intelligence Analyst list.'],
        ItxmSpecialist: ['ItxmSpecialist must be picked from the ITXM Specialist list.'],
      },
    };
    expect(validationMessage(problem)).toBe(
      'IntelligenceAnalyst must be picked from the Intelligence Analyst list. ItxmSpecialist must be picked from the ITXM Specialist list.'
    );
  });

  it('returns undefined when there are no field errors', () => {
    expect(validationMessage({ title: 'Bad Request' })).toBeUndefined();
    expect(validationMessage({ errors: {} })).toBeUndefined();
    expect(validationMessage({ errors: ['not', 'an', 'object'] })).toBeUndefined();
    expect(validationMessage(undefined)).toBeUndefined();
  });
});
