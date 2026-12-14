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
                <p id="smsLoginHint" role="alert" class="text-danger" hidden></p>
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
    (function () {
        var prm = Sys.WebForms.PageRequestManager.getInstance();
        var phonePanelId = '<%= pnlPhoneNumber.ClientID %>';
        var generateBtnId = '<%= btnGenerate.ClientID %>';
        var codeInputId = '<%= tbCode.ClientID %>';
        var loginBtnId = '<%= btnLogin.ClientID %>';

        // Set in beginRequest, when the request is really being sent, and cleared in endRequest.
        var loginPending = false;
        var generatePending = false;
        // True while an Enter press on the phone number waits to click Generate Code.
        var generateQueued = false;

        function codeControls() {
            var input = document.getElementById(codeInputId);
            var button = document.getElementById(loginBtnId);
            if (!input || !button) {
                return null;
            }
            return {
                input: input,
                button: button,
                hint: document.getElementById('smsLoginHint'),
                status: document.getElementById('smsLoginStatus')
            };
        }

        function showHint(controls, text) {
            controls.hint.textContent = text;
            controls.hint.hidden = !text;
        }

        function setLocked(controls, locked) {
            // Read-only, not disabled, so the code stays in the form data.
            controls.input.readOnly = locked;
            controls.button.classList.toggle('disabled', locked);
            controls.button.setAttribute('aria-disabled', String(locked));
            controls.button.textContent = locked ? 'Logging in…' : 'Login';
            controls.status.textContent = locked ? controls.button.textContent : '';
        }

        // Unlocks controls that are still locked, which means the server did not replace them.
        function unlock(message) {
            var controls = codeControls();
            if (!controls || !controls.input.readOnly) {
                return;
            }
            setLocked(controls, false);
            // The server may have used the code up before the request failed.
            controls.input.value = '';
            showHint(controls, message);
            controls.input.focus();
        }

        function bindPhonePanel() {
            var phonePanel = document.getElementById(phonePanelId);
            var generateBtn = document.getElementById(generateBtnId);
            if (!phonePanel || !generateBtn || phonePanel.dataset.smsBound) {
                return;
            }

            phonePanel.dataset.smsBound = 'true';
            phonePanel.addEventListener('keydown', function (e) {
                if (e.key !== 'Enter' && e.keyCode !== 13) {
                    return;
                }

                e.preventDefault();
                if (generateQueued || generatePending) {
                    return;
                }

                // Trigger blur so PhoneNumberBox formats the value
                // before validation runs
                if (document.activeElement) {
                    document.activeElement.blur();
                }
                // Allow the blur/format handler to complete, then submit
                generateQueued = true;
                setTimeout(function () {
                    generateQueued = false;
                    generateBtn.click();
                }, 100);
            });
        }

        function bindCodePanel() {
            var controls = codeControls();
            if (!controls || controls.input.dataset.smsBound) {
                return;
            }

            controls.input.dataset.smsBound = 'true';

            // Auto-submit, Enter (DefaultButton) and manual clicks all pass through here.
            controls.button.addEventListener('click', function (e) {
                if (loginPending) {
                    e.preventDefault();
                    return;
                }

                var digits = controls.input.value.replace(/\D/g, '');
                controls.input.value = digits;
                if (digits.length !== 6) {
                    e.preventDefault();
                    showHint(controls, 'Enter all 6 digits of your code.');
                    controls.input.focus();
                }
            });

            // Autofill can set the value with only a change event.
            function codeChanged() {
                if (loginPending) {
                    return;
                }

                var digits = controls.input.value.replace(/\D/g, '');
                if (digits !== controls.input.value) {
                    controls.input.value = digits;
                }
                showHint(controls, '');
                if (digits.length === 6) {
                    controls.button.click();
                }
            }

            controls.input.addEventListener('input', codeChanged);
            controls.input.addEventListener('change', codeChanged);
        }

        prm.add_initializeRequest(function (sender, args) {
            var element = args.get_postBackElement();
            var isGenerate = !!element && element.id === generateBtnId;

            // A second request would abort the pending one in the browser while the server
            // still runs both, and a login the server finished would have used up the code.
            if (loginPending || (generatePending && isGenerate)) {
                args.set_cancel(true);
            }
        });

        // The form locks here, not on click, so it locks only when a request is sent.
        prm.add_beginRequest(function (sender, args) {
            var element = args.get_postBackElement();
            var id = element ? element.id : '';
            if (id === loginBtnId) {
                var controls = codeControls();
                if (controls) {
                    loginPending = true;
                    setLocked(controls, true);
                }
            } else if (id === generateBtnId) {
                generatePending = true;
            }
        });

        prm.add_endRequest(function () {
            var loginEnded = loginPending;
            loginPending = false;
            generatePending = false;
            if (loginEnded) {
                // A login that redirects doesn't get here, and a rejected code brings new controls.
                unlock('We could not finish logging you in. Enter your code again. If it is not accepted, reload this page to get a new code.');
            }
            bindPhonePanel();
            bindCodePanel();
        });

        // A successful login redirects without an endRequest, so a page restored by Back is still locked.
        window.addEventListener('pageshow', function (e) {
            if (e.persisted) {
                loginPending = false;
                generatePending = false;
                unlock('');
            }
        });

        bindPhonePanel();
        bindCodePanel();
    })();
</script>
