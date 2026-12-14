import {useState} from 'react';

function readDraft<T>(key: string, isDraft: (value: unknown) => value is T): T | null {
  try {
    const stored = localStorage.getItem(key);
    if (stored === null) return null;

    const value: unknown = JSON.parse(stored);
    return isDraft(value) ? value : null;
  } catch {
    return null;
  }
}

export function useLocalDraft<T>(key: string, isDraft: (value: unknown) => value is T) {
  const load = () => ({key, draft: readDraft(key, isDraft), storageError: false});
  const [snapshot, setSnapshot] = useState(load);
  const current = snapshot.key === key ? snapshot : load();

  if (current !== snapshot) setSnapshot(current);

  function saveDraft(draft: T) {
    let storageError = false;
    try {
      localStorage.setItem(key, JSON.stringify(draft));
    } catch {
      storageError = true;
    }
    setSnapshot(previous => previous.key === key ? {key, draft, storageError} : previous);
  }

  function clearDraft(expectedDraft: T) {
    let storageError = false;
    try {
      // A save in another tab may have replaced the draft since the editor read it.
      if (localStorage.getItem(key) === JSON.stringify(expectedDraft)) {
        localStorage.removeItem(key);
      }
    } catch {
      storageError = true;
    }
    setSnapshot(previous => previous.key === key && previous.draft === expectedDraft
      ? {key, draft: null, storageError}
      : previous);
  }

  return {draft: current.draft, storageError: current.storageError, saveDraft, clearDraft};
}
