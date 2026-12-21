/* =====================================================================================
   NFA.Api – 04 Form registrations used by the authorisation screen (NFA_FORMS).
   Adds the two admin pages if they are not registered yet. Existing rows are not changed.
   ===================================================================================== */
IF NOT EXISTS (SELECT 1 FROM dbo.NFA_FORMS WHERE NFA_FORM_NAME = 'mentuser')
    INSERT INTO dbo.NFA_FORMS (NFA_FORM_NAME, NFA_MENU_NAME, NFA_FORM_DESCRIPTION) VALUES ('mentuser', 'Administration - User Maintenance', 'User master and menu authorisation');
IF NOT EXISTS (SELECT 1 FROM dbo.NFA_FORMS WHERE NFA_FORM_NAME = 'routing')
    INSERT INTO dbo.NFA_FORMS (NFA_FORM_NAME, NFA_MENU_NAME, NFA_FORM_DESCRIPTION) VALUES ('routing', 'Administration - Release Strategy', 'Release strategy (routing) maintenance');
GO
/* Check the pages the API resolves through NFA_DOCUMENT_SCREEN (NDS_URL must start with the page id): */
-- SELECT NDS_CODE, FK_NMG_CODE, FK_NDM_CODE, NDS_DESC, NDS_URL FROM dbo.NFA_DOCUMENT_SCREEN WHERE NDS_ACTIVE = 1 ORDER BY FK_NMG_CODE, NDS_CODE;
