// Configuration for the four near-identical commercial screens.
// Only title, form id and preset department differ in the legacy code-behind (cmbDepartment.SelectedValue).
import { ROUTES } from '../../routes/routePaths';

export const COMMERCIAL_SCREENS = {
  packingBag: {
    formId: 'packingBag', legacy: 'packingBag.aspx', title: 'Packing Bag', icon: 'fa-solid fa-bag-shopping',
    subtitle: 'Commercial NFA for packing bag rates and supply', departmentCode: 242, descriptionMax: 400, route: ROUTES.PACKING_BAG,
  },
  fuelproc: {
    formId: 'fuelproc', legacy: 'fuelproc.aspx', title: 'Fuel Procurement', icon: 'fa-solid fa-gas-pump',
    subtitle: 'Commercial NFA for coal, pet coke and alternate fuel procurement', departmentCode: 243, descriptionMax: 400, route: ROUTES.FUEL,
  },
  commercialService: {
    formId: 'commercialService', legacy: 'commercialService.aspx', title: 'Commercial Service', icon: 'fa-solid fa-screwdriver-wrench',
    subtitle: 'Commercial NFA for service contracts', departmentCode: 242, descriptionMax: null, route: ROUTES.COMM_SERVICE,
  },
  CommercialRawMaterial: {
    formId: 'CommercialRawMaterial', legacy: 'CommercialRawMaterial.aspx', title: 'Commercial Raw Material', icon: 'fa-solid fa-cubes',
    subtitle: 'Commercial NFA for raw material procurement', departmentCode: 247, descriptionMax: 400, route: ROUTES.RAW_MATERIAL,
  },
};
