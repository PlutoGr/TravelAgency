import { create } from 'zustand';

type MessagesUiState = {
  phoneDialogOpen: boolean;
  setPhoneDialogOpen: (open: boolean) => void;
};

/** Признак открытого диалога на узком экране: макет прячет шапку сайта. */
export const useMessagesUiStore = create<MessagesUiState>((set) => ({
  phoneDialogOpen: false,
  setPhoneDialogOpen: (open) => set({ phoneDialogOpen: open }),
}));
