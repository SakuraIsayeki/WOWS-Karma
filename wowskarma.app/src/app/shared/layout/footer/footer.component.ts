import {Component, inject} from "@angular/core";
import { map } from "rxjs/operators";
import { environment } from "src/environments/environment";
import { ApiRegion } from "src/app/models/ApiRegion";
import { AppConfigService } from "src/app/services/app-config.service";
import { AuthService } from "src/app/services/auth.service";

@Component({
  selector: "app-footer",
  templateUrl: "./footer.component.html",
  styleUrls: ["./footer.component.scss"],
})
export class FooterComponent {

  public appConfig: AppConfigService = inject(AppConfigService);

  public currentRegion: ApiRegion | undefined = AppConfigService.GetApiRegionFromLocation();
  public currentApiHost: string = environment.apiHost[this.appConfig.currentRegion];

  protected readonly canViewQuartzDashboard$ = inject(AuthService).userInfo$.pipe(
    map(user => AuthService.IsInRole(user, "admin") || AuthService.IsInRole(user, "mod")),
  );
}

