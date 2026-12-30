import { http } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ROUTES } from '../routes/routePaths';

// Routes that show a live count badge in the sidebar.
const BADGE_BY_PATH = { [ROUTES.APPROVAL]: 'pending', [ROUTES.PEER_REVIEW]: 'reviews', [ROUTES.SME_REVIEW]: 'smeReviews' };

/**
 * GET /api/menu -> sidebar groups. The menu is maintained in the DB
 * (NFA_MENU_GROUP main menus + NFA_FORMS sub menus, NFA_URL = route) and the
 * server already filters items to what the signed-in user may open.
 */
export const menuService = {
  async getMenu() {
    const groups = (await http.get(API.menu)) || [];
    return groups.map((g) => {
      const items = (g.items || []).map((i) => ({
        key: `f${i.code}`,
        label: i.label,
        icon: i.icon || 'fa-solid fa-circle',
        path: i.url,
        formId: i.formId || undefined,
        badge: BADGE_BY_PATH[i.url],
      }));
      // Standalone main menu (single self-item, e.g. Dashboard) -> flat top-level link.
      if (items.length === 1 && items[0].label === g.label) {
        return { key: `g${g.code}`, label: g.label, icon: g.icon || items[0].icon, path: items[0].path };
      }
      return { key: `g${g.code}`, label: g.label, icon: g.icon, children: items };
    });
  },
};
