// Master-table maintenance config — mirrors the backend MasterTableDef whitelist.
// Each entry drives one "<Table> Maintenance" screen (grid + Add/Edit form + Active/Inactive).
// Column types: text | memo | int | select. 1 = Active, 2 = Inactive.
// A 'select' column renders a dropdown. Give it either `options` (static [{value,label}]) or
// `source` (the key of another master table; its active rows become the options, value = that
// table's PK, label = its first display column). Deactivated source rows are never offered.

const col = (name, label, type = 'text', opts = {}) => ({
  name, label, type, required: !!opts.required, maxLen: opts.maxLen || 0,
  editable: opts.editable !== false, inList: opts.inList !== false,
  options: opts.options || null, source: opts.source || null,
  // For a source select: which source column supplies the stored value / the label, and whether it is text.
  valueCol: opts.valueCol || null, labelCol: opts.labelCol || null, textValue: !!opts.textValue,
});
// Non-identity tables let the user type the primary-key code on Add (read-only on Edit).
const pkCol = () => col('__PK__', 'Code', 'int', { required: true });

const def = (key, { table, pk, pkIdentity, title, icon, activeCol = null, columns, readOnly = false }) => ({
  key, table, pk, pkIdentity, title, icon, activeCol, readOnly,
  // form columns: PK first for non-identity tables, then the data columns
  columns: (pkIdentity ? columns : [{ ...pkCol(), name: pk, label: 'Code' }, ...columns]),
});

export const MASTER_TABLES = {
  business: def('business', { table: 'NFA_BUSINESS', pk: 'NB_CODE', pkIdentity: true, title: 'Business', icon: 'fa-solid fa-building', activeCol: 'NB_ACTIVE',
    columns: [col('NB_DESC', 'Business Name', 'text', { required: true, maxLen: 50 })] }),

  designation: def('designation', { table: 'NFA_DESIGNATION', pk: 'ND_CODE', pkIdentity: false, title: 'Designation', icon: 'fa-solid fa-id-badge', activeCol: 'ND_ACTIVE',
    columns: [col('ND_DESC', 'Designation', 'text', { required: true, maxLen: 100 })] }),

  doctyp: def('doctyp', { table: 'NFA_DOCTYP_MST', pk: 'NDM_CODE', pkIdentity: true, title: 'Document Type', icon: 'fa-solid fa-file-signature', activeCol: 'NDM_ACTIVE',
    columns: [col('NDM_DESC', 'Description', 'text', { required: true, maxLen: 50 }), col('NDM_INITIALS', 'Initials', 'text', { maxLen: 5 }), col('NDM_INITIALS_FLAG', 'Initials Flag', 'int')] }),

  'document-type': def('document-type', { table: 'NFA_DOCUMENT_TYPE', pk: 'NDT_CODE', pkIdentity: true, title: 'Document Type', icon: 'fa-solid fa-file-lines', activeCol: 'NDT_ACTIVE',
    columns: [col('NDT_DESC', 'Description', 'text', { required: true, maxLen: 50 }), col('NDT_CUSTOM_NFA', 'Custom NFA (1 = Yes)', 'int'),
      col('NDT_DOA_FLAG', 'DOA Flag', 'int'), col('NDT_DOCUMENT_NUMBER', 'Document Number Prefix', 'text', { maxLen: 50 }),
      col('NDT_FIELD', 'Field', 'text', { maxLen: 100 }), col('NDT_FIELD_VALUE', 'Field Value', 'text', { maxLen: 100 })] }),

  forms: def('forms', { table: 'NFA_FORMS', pk: 'NFA_FORM_CODE', pkIdentity: true, title: 'Sub Menu & Forms', icon: 'fa-solid fa-window-maximize', activeCol: 'NFA_FORM_ACTIVE',
    columns: [col('NFA_FORM_NAME', 'Form Name', 'text', { required: true, maxLen: 50 }), col('NFA_MENU_NAME', 'Menu Name', 'text', { maxLen: 50 }), col('NFA_FORM_DESCRIPTION', 'Description', 'memo')] }),

  functions: def('functions', { table: 'NFA_FUNCTIONS', pk: 'NF_CODE', pkIdentity: false, title: 'Functions', icon: 'fa-solid fa-diagram-project', activeCol: 'NF_ACTIVE',
    columns: [col('NF_DESC', 'Function', 'text', { required: true, maxLen: 50 }), col('NF_FUNCTION_HRNM', 'HR Name / Mapping', 'memo')] }),

  lines: def('lines', { table: 'NFA_LINE_MASTER', pk: 'NLM_CODE', pkIdentity: true, title: 'Lines', icon: 'fa-solid fa-industry', activeCol: 'NLM_ACTIVE',
    columns: [col('NLM_DESC', 'Line', 'text', { required: true, maxLen: 50 }), col('NLM_OU', 'Operating Units', 'select', { source: 'operating-units' })] }),

  'mail-templates': def('mail-templates', { table: 'NFA_MAIL_TEMPLATES', pk: 'NMT_CODE', pkIdentity: true, title: 'Mail Templates', icon: 'fa-solid fa-envelope-open-text',
    columns: [col('NMT_ACTION', 'Action', 'text', { required: true, maxLen: 50 }),
      col('NMT_RECEIPENT_TO', 'Recipient To', 'select', { source: 'mail-recipient-info', valueCol: 'NMRI_DESC', labelCol: 'NMRI_DESC', textValue: true }),
      col('NMT_RECEIPENT_CC', 'Recipient CC', 'select', { source: 'mail-recipient-info', valueCol: 'NMRI_DESC', labelCol: 'NMRI_DESC', textValue: true }),
      col('NMT_MAIL_BODY', 'Mail Body', 'html', { inList: false })] }),

  'mail-recipient-info': def('mail-recipient-info', { table: 'NFA_MAIL_RECIPIENT_INFO', pk: 'NMRI_CODE', pkIdentity: true, title: 'Mail Recipient Info', icon: 'fa-solid fa-address-book', activeCol: null, readOnly: true,
    columns: [col('NMRI_DESC', 'Category', 'text', { maxLen: 100 }), col('NMRI_INFORMATION', 'Used For', 'memo')] }),

  'menu-group': def('menu-group', { table: 'NFA_MENU_GROUP', pk: 'NMG_CODE', pkIdentity: true, title: 'Master Menu', icon: 'fa-solid fa-bars', activeCol: null,
    columns: [col('NMG_DESC', 'Description', 'text', { required: true, maxLen: 200 }), col('NMG_POSITION', 'Position', 'int'), col('NMG_ICON', 'Icon', 'text', { maxLen: 200 }), col('NMG_URL', 'URL', 'text', { maxLen: 50 })] }),

  'operating-units': def('operating-units', { table: 'NFA_OPERATING_UNITS', pk: 'NOU_CODE', pkIdentity: true, title: 'Operating Units', icon: 'fa-solid fa-sitemap', activeCol: 'NOU_ACTIVE',
    columns: [col('NOU_OU_DESC', 'Operating Unit', 'text', { required: true, maxLen: 25 }),
      col('NOU_BUSINESS', 'Business Code', 'select', { source: 'business' }),
      col('NOU_PLANT_NONPLANT', 'Plant / Non-Plant', 'select', { options: [{ value: 1, label: 'Plant' }, { value: 2, label: 'Non-Plant' }] })] }),

  'pr-group': def('pr-group', { table: 'NFA_PR_GROUP', pk: 'NG_PK_ID', pkIdentity: true, title: 'PR Group', icon: 'fa-solid fa-layer-group', activeCol: 'NPG_ACTIVE',
    columns: [col('NPG_CODE', 'PR Group Code', 'int', { required: true }), col('NPG_DESC', 'Code (3)', 'text', { maxLen: 3 }), col('NPG_DESC2', 'Description', 'text', { maxLen: 250 }),
      col('NPG_GROUP_NAME', 'Function Code', 'select', { source: 'functions' })] }),

  region: def('region', { table: 'NFA_REGION', pk: 'NR_CODE', pkIdentity: false, title: 'Region', icon: 'fa-solid fa-map-location-dot', activeCol: 'NR_ACTIVE',
    columns: [col('NR_DESC', 'Region', 'text', { required: true, maxLen: 50 })] }),

  'user-type': def('user-type', { table: 'NFA_USER_TYPE', pk: 'NUT_CODE', pkIdentity: false, title: 'User Type', icon: 'fa-solid fa-user-tag', activeCol: 'NUT_ACTIVE',
    columns: [col('NUT_DESC', 'User Type', 'text', { required: true, maxLen: 50 }),
      col('NUT_APPROVER_FLAG', 'Approver', 'select', { options: [{ value: 0, label: 'No' }, { value: 1, label: 'Yes' }] })] }),
};

// Order shown in the menu.
export const MASTER_TABLE_LIST = [
  'business', 'operating-units', 'pr-group', 'functions', 'lines', 'region', 'designation',
  'user-type', 'doctyp', 'forms', 'menu-group', 'mail-templates', 'mail-recipient-info',
].map((k) => MASTER_TABLES[k]);
