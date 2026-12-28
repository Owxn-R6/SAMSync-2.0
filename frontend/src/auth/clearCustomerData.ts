import { forgetListState } from '../hooks/useListState';

/**
 * Removes copies of customer data kept in this browser (issue #213). Preferences such as the theme and
 * saved views stay.
 */
export function clearCustomerData(): void {
  forgetListState();
  try {
    for (const key of ['samsync_workspace_data_v2', 'samsync_page_studio_v1', 'samsync_calendar_local_events_v1', 'samsync_demo_notifications_v1']) {
      window.localStorage.removeItem(key);
    }
  } catch {
    // Storage is unavailable, so there is nothing to remove
  }
}
