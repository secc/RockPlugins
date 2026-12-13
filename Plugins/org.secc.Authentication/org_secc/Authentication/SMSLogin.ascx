<%@ Control Language="C#" AutoEventWireup="true" CodeFile="SMSLogin.ascx.cs" Inherits="RockWeb.Plugins.org_secc.Authentication.SMSLogin" %>
<asp:UpdatePanel ID="upnlContent" runat="server">
    <ContentTemplate>
        <div class="col-md-12">

            <legend>Mobile Login</legend>
            <asp:Panel ID="pnlPhoneNumber" runat="server" DefaultButton="btnGenerate">
                <asp:ValidationSummary ID="valSummary" runat="server" ValidationGroup="PhoneNumber" HeaderText="Please Correct the Following" CssClass="alert alert-danger" />
                <p>
                    <asp:Label Text="" ID="lbPrompt" runat="server" />
                </p>

                <Rock:PhoneNumberBox ID="tbPhoneNumber" runat="server" Label="Mobile Phone Number"
                    Required="true" DisplayRequiredIndicator="false" ValidationGroup="PhoneNumber" />
                <asp:RegularExpressionValidator ID="validateEmail" runat="server" ErrorMessage="Please enter a valid phone number." ControlToValidate="tbPhoneNumber"
                    ValidationExpression="^(\+\d{1,2}\s)?\(?\d{3}\)?[\s.-]\d{3}[\s.-]\d{4}$" ValidationGroup="PhoneNumber" Display="None" />

                <Rock:BootstrapButton ID="btnGenerate" runat="server" Text="Generate Code" CssClass="btn btn-primary" OnClick="btnGenerate_Click" ValidationGroup="PhoneNumber" CausesValidation="true" />
            </asp:Panel>

            <asp:Panel runat="server" ID="pnlCode" Visible="false" DefaultButton="btnLogin">
                <p>Enter the 6-digit code we sent you. You’ll be logged in automatically.</p>
                <Rock:NotificationBox ID="nbError" Visible="false" NotificationBoxType="Danger" runat="server" />
                <Rock:RockTextBox runat="server" Label="Code" ID="tbCode" Required="true" DisplayRequiredIndicator="false" ValidationGroup="Code" />
                <asp:LinkButton runat="server" ID="btnLogin" Text="Login" CssClass="btn btn-primary" OnClick="btnLogin_Click" ValidationGroup="Code" CausesValidation="true" />
                <span id="smsLoginStatus" role="status" class="sr-only"></span>
            </asp:Panel>

            <asp:Panel runat="server" ID="pnlResolve" Visible="false">
                <p>
                    <asp:Label runat="server" ID="lbResolve" />
                </p>
                <Rock:BootstrapButton runat="server" ID="btnResolve" Visible="false" CssClass="btn btn-primary" Text="Update Mobile Phone Number" OnClick="btnResolve_Click" />
                <Rock:BootstrapButton runat="server" ID="btnCancel" CssClass="btn btn-default" Text="Cancel" OnClick="btnCancel_Click" />
            </asp:Panel>
        </div>
    </ContentTemplate>
</asp:UpdatePanel>

<script type="text/javascript">
    function smsLoginSetup() {
        // Phone number panel: handle Enter key to submit
        var phonePanel = document.getElementById('<%= pnlPhoneNumber.ClientID %>');
        var generateBtn = document.getElementById('<%= btnGenerate.ClientID %>');
        if (phonePanel && generateBtn && !phonePanel.dataset.smsBound) {
            phonePanel.dataset.smsBound = 'true';
            phonePanel.addEventListener('keydown', function (e) {
                if (e.key === 'Enter' || e.keyCode === 13) {
                    e.preventDefault();
                    // Trigger blur so PhoneNumberBox formats the value
                    // before validation runs
                    if (document.activeElement) {
                        document.activeElement.blur();
                    }
                    // Allow the blur/format handler to complete, then submit
                    setTimeout(function () {
                        generateBtn.click();
                    }, 100);
                }
            });
        }

        var codeInput = document.getElementById('<%= tbCode.ClientID %>');
        var loginBtn = document.getElementById('<%= btnLogin.ClientID %>');
        var statusEl = document.getElementById('smsLoginStatus');
        if (!codeInput || !loginBtn) {
            return;
        }

        function canSubmit() {
            return !codeInput.readOnly && /^\d{6}$/.test(codeInput.value);
        }

        function updateButton() {
            var disabled = !canSubmit();
            loginBtn.classList.toggle('disabled', disabled);
            loginBtn.setAttribute('aria-disabled', String(disabled));
        }

        // A failed async request can leave the original controls in place.
        if (codeInput.dataset.smsBound) {
            if (codeInput.readOnly) {
                codeInput.readOnly = false;
                loginBtn.textContent = 'Login';
                statusEl.textContent = '';
                updateButton();
                codeInput.focus();
            }
            return;
        }

        codeInput.dataset.smsBound = 'true';
        updateButton();
        // Auto-submit, Enter (DefaultButton) and manual clicks all pass through here.
        loginBtn.addEventListener('click', function (e) {
            if (!canSubmit()) {
                e.preventDefault();
                return;
            }

            // Keep the code in the form data while the postback is in flight.
            codeInput.readOnly = true;
            updateButton();
            loginBtn.textContent = 'Logging in…';
            statusEl.textContent = loginBtn.textContent;
        });

        codeInput.addEventListener('input', function () {
            if (codeInput.readOnly) {
                return;
            }
            codeInput.value = codeInput.value.replace(/\D/g, '');
            if (canSubmit()) {
                loginBtn.click();
            } else {
                updateButton();
            }
        });
    }
    smsLoginSetup();
    Sys.WebForms.PageRequestManager.getInstance().add_endRequest(smsLoginSetup);
</script>
