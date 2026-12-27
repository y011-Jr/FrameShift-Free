# SignPath application and signing setup

Status: proposed, **not yet approved**. See the official requirements:
- https://signpath.org/terms
- https://signpath.org/apply
- https://docs.signpath.io/trusted-build-systems/github

1. Publish this standalone MIT-licensed Free project in a public repository under the owner's verified account. Enable MFA, document real maintainers, reviewers and approvers.
2. Ensure public documentation, project history and a correctly labelled initial release satisfy the provider's requirements. SignPath evaluates ownership, reputation and safety; an open-source license alone is not sufficient. Do not fabricate project activity or reputation.
3. Apply with the actual repository URL, official website and owner contact information. No claim of provider endorsement until accepted.
4. Once approved, link the GitHub trusted build system and install the official SignPath GitHub App with access limited to this repository. Configure metadata restrictions for FrameShift Tweaks product and matching file version, the one executable and the reviewed release policy.
5. Configure organization ID, project slug, signing policy slug and artifact configuration slug from the real SignPath project. Store the API token only as a GitHub repository secret. Do not reveal or commit it.
6. Extend the reviewed build workflow with the documented SignPath action: signpath/github-action-submit-signing-request@v3 (verify and pin trusted action revisions during onboarding). Submit the uploaded artifact from the repository's GitHub-hosted build, wait for approval, and retrieve the signed artifact.
7. Verify signature and completed release gates. The storefront download can point to the verified signed artifact only after approval and testing. Update code-signing policy to show the provider and verified team roles only then.

No Microsoft Store submission, paid-plan access, payment changes or domain changes are part of this process.
