import { createContext, useContext } from 'react';

// The dashboard-specific pieces the graph components use, supplied by the hosting view so this folder stays
// identical in the subject and admin dashboards:
//
//   apiClient  the dashboard's ApiClient (graph, provenance, and suppression methods)
//   Modal      ({ title, ariaLabel, size: 'sm' | 'md' | 'lg' | 'xl' | 'full' (95% of the window), onClose, footer, children }) => element;
//              `title` may be an element (the details modal's header), then `ariaLabel` names the dialog;
//              `footer` is rendered in a fixed footer below the scrolling body
//   Table      ({ columns: [{ key, label, render(row), sortable }], data, loading, onRowClick, emptyMessage,
//               tableId }) => element
//   JsonBlock  ({ value, label }) => element
//   Pill       ({ label, tone: 'success' | 'danger' | 'warning' | 'info' | 'neutral' }) => element
//   CopyId     ({ value }) => element: the dashboard's copyable id (fixed-width text and its copy-to-clipboard button)
//   btn        { primary, secondary, danger, small } class names
export const GraphKitContext = createContext(null);

export function useGraphKit() {
  const kit = useContext(GraphKitContext);
  if (!kit) throw new Error('Graph components must be rendered inside a GraphKitContext provider.');
  return kit;
}
