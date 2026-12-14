import api from '../api.ts';
import {AtomicRubricDefinition, AtomicRubricVersion, AtomicRubricVersionSummary} from '../../types/AtomicRubricTypes.ts';
const url = (id: string) => `/assignments/${id}/atomic-rubrics`;
export const listRubrics = async (id: string) => (await api.get<AtomicRubricVersionSummary[]>(url(id))).data;
export const getRubric = async (id: string, version: string) => (await api.get<AtomicRubricVersion>(`${url(id)}/${version}`)).data;
export const publishRubric = async (id: string, definition: AtomicRubricDefinition, publicationId: string) =>
  (await api.post<AtomicRubricVersion>(url(id), definition, {
    headers: {'Idempotency-Key': publicationId},
  })).data;
